using System.IO.Pipes;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace NorseGames.Launcher.Core;

/// <summary>
/// One launcher at a time. Closing the window can leave it by the clock, so opening it again has to bring that one back
/// instead of starting another. The first holds a lock; the next finds it taken, hands over what it was started with and
/// ends.
/// </summary>
public sealed class SingleInstance : IDisposable
{
    private readonly CancellationTokenSource _closing = new();
    private readonly string _pipe;
    private FileStream? _lock;

    private SingleInstance(FileStream held, string pipe)
    {
        _lock = held;
        _pipe = pipe;
    }

    /// <summary>Another launcher was started, with these arguments. Comes from a thread of its own.</summary>
    public event Action<string[]>? Opened;

    /// <summary>
    /// Takes the place of the one launcher, or gives null when another has it and has been told of
    /// <paramref name="arguments"/>. One that has the place but does not answer is closing: waits for it to be gone, and
    /// throws <see cref="IOException"/> when it is not in time.
    /// </summary>
    /// <param name="folder">Where the lock file is.</param>
    /// <param name="scope">What makes a launcher another launcher: which servers it talks to.</param>
    public static SingleInstance? Claim(string folder, string scope, string[] arguments, TimeSpan patience)
    {
        Directory.CreateDirectory(folder);
        var id = Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(Path.GetFullPath(folder) + "|" + scope)))[..16];
        var path = Path.Combine(folder, $"running-{id}.lock");
        var pipe = "norse-launcher-" + id;
        var until = DateTime.UtcNow + patience;
        while (true)
        {
            try
            {
                var held = new FileStream(path, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
                var instance = new SingleInstance(held, pipe);
                _ = Task.Run(instance.ListenAsync);
                return instance;
            }
            catch (IOException) when (DateTime.UtcNow < until)
            {
                if (Tell(pipe, arguments))
                    return null;
                Thread.Sleep(100);
            }
        }
    }

    private static bool Tell(string pipe, string[] arguments)
    {
        try
        {
            using var client = new NamedPipeClientStream(".", pipe, PipeDirection.InOut, PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
            client.Connect(500);
            using var writer = new StreamWriter(client, leaveOpen: true) { AutoFlush = true };
            writer.WriteLine(JsonSerializer.Serialize(arguments));
            // Only an answer says that the other launcher is alive and has it.
            using var reader = new StreamReader(client, leaveOpen: true);
            var answer = reader.ReadLineAsync();
            return answer.Wait(TimeSpan.FromSeconds(2)) && answer.Result == "ok";
        }
        catch (Exception e) when (e is IOException or TimeoutException or UnauthorizedAccessException or AggregateException)
        {
            return false;
        }
    }

    private async Task ListenAsync()
    {
        var ct = _closing.Token;
        while (!ct.IsCancellationRequested)
        {
            try
            {
                await using var server = new NamedPipeServerStream(_pipe, PipeDirection.InOut, 1, PipeTransmissionMode.Byte,
                    PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
                await server.WaitForConnectionAsync(ct);
                using var patience = CancellationTokenSource.CreateLinkedTokenSource(ct);
                patience.CancelAfter(TimeSpan.FromSeconds(5));
                using var reader = new StreamReader(server, leaveOpen: true);
                var line = await reader.ReadLineAsync(patience.Token);
                var arguments = line is { Length: < 10_000 } ? JsonSerializer.Deserialize<string[]>(line) ?? [] : [];
                await server.WriteAsync("ok\n"u8.ToArray(), patience.Token);
                // Until the caller has read it and hangs up: closing at once would take the answer away.
                await reader.ReadLineAsync(patience.Token);
                Opened?.Invoke(arguments);
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                return;
            }
            catch (Exception e) when (e is IOException or JsonException or OperationCanceledException or UnauthorizedAccessException)
            {
                // Whoever called hung up, or the pipe is taken for a moment.
                await Task.Delay(200, CancellationToken.None);
            }
        }
    }

    /// <summary>Gives up the place: for the launcher that is started in this one's stead.</summary>
    public void Dispose()
    {
        _closing.Cancel();
        _lock?.Dispose();
        _lock = null;
    }
}
