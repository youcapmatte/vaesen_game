using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Text;

namespace NorseGames.Launcher.Core;

public static class CredentialStore
{
    /// <summary>The name the launcher's secret goes under in the system's store.</summary>
    public const string DefaultName = "Norse Games Launcher";

    /// <summary>The store of the system the launcher runs on.</summary>
    public static ICredentialStore ForThisMachine(string name = DefaultName) =>
        OperatingSystem.IsWindows() ? new WindowsCredentialStore(name) :
        OperatingSystem.IsMacOS() ? new CommandCredentialStore(new MacKeychain(name)) :
        new CommandCredentialStore(new LinuxSecretService(name));
}

/// <summary>Holds the secret for as long as the process lives. For tests, and for machines without a store.</summary>
public sealed class MemoryCredentialStore : ICredentialStore
{
    public string? Secret { get; set; }
    public bool IsAvailable => true;
    public string? Load() => Secret;
    public void Save(string secret) => Secret = secret;
    public void Delete() => Secret = null;
}

/// <summary>Windows Credential Manager: a generic credential of the signed-in Windows user.</summary>
[SupportedOSPlatform("windows")]
public sealed class WindowsCredentialStore(string name) : ICredentialStore
{
    private const uint Generic = 1;
    private const uint PersistLocalMachine = 2;
    private const int NotFound = 1168;

    public bool IsAvailable => true;

    public string? Load()
    {
        if (!CredRead(name, Generic, 0, out var pointer))
            return null;
        try
        {
            var credential = Marshal.PtrToStructure<Credential>(pointer);
            if (credential.Blob == IntPtr.Zero || credential.BlobSize == 0)
                return null;
            var bytes = new byte[credential.BlobSize];
            Marshal.Copy(credential.Blob, bytes, 0, bytes.Length);
            return Encoding.UTF8.GetString(bytes);
        }
        finally
        {
            CredFree(pointer);
        }
    }

    public void Save(string secret)
    {
        var bytes = Encoding.UTF8.GetBytes(secret);
        var blob = Marshal.AllocCoTaskMem(bytes.Length);
        var target = Marshal.StringToCoTaskMemUni(name);
        var user = Marshal.StringToCoTaskMemUni(Environment.UserName);
        try
        {
            Marshal.Copy(bytes, 0, blob, bytes.Length);
            var credential = new Credential
            {
                Type = Generic,
                TargetName = target,
                UserName = user,
                Blob = blob,
                BlobSize = (uint)bytes.Length,
                Persist = PersistLocalMachine,
            };
            if (!CredWrite(ref credential, 0))
                throw new IOException("Windows did not keep the sign-in.", new Win32Exception(Marshal.GetLastWin32Error()));
        }
        finally
        {
            Marshal.FreeCoTaskMem(blob);
            Marshal.FreeCoTaskMem(target);
            Marshal.FreeCoTaskMem(user);
        }
    }

    public void Delete()
    {
        if (!CredDelete(name, Generic, 0) && Marshal.GetLastWin32Error() is var error && error != NotFound)
            throw new IOException("Windows did not remove the sign-in.", new Win32Exception(error));
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Credential
    {
        public uint Flags;
        public uint Type;
        public IntPtr TargetName;
        public IntPtr Comment;
        public uint LastWrittenLow;
        public uint LastWrittenHigh;
        public uint BlobSize;
        public IntPtr Blob;
        public uint Persist;
        public uint AttributeCount;
        public IntPtr Attributes;
        public IntPtr TargetAlias;
        public IntPtr UserName;
    }

    [DllImport("advapi32.dll", EntryPoint = "CredReadW", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool CredRead(string target, uint type, uint flags, out IntPtr credential);

    [DllImport("advapi32.dll", EntryPoint = "CredWriteW", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool CredWrite(ref Credential credential, uint flags);

    [DllImport("advapi32.dll", EntryPoint = "CredDeleteW", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool CredDelete(string target, uint type, uint flags);

    [DllImport("advapi32.dll")]
    private static extern void CredFree(IntPtr credential);
}

/// <summary>How a system's own command-line tool is asked to keep, give and remove one secret.</summary>
public interface ISecretCommand
{
    string Program { get; }
    /// <summary>Arguments, and what to write to the tool's input (the secret never goes on a command line, where other programs can read it).</summary>
    (string[] Arguments, string? Input) Save(string secret);
    string[] Load { get; }
    string[] Delete { get; }
    /// <summary>Takes the secret out of what the tool printed for <see cref="Load"/>.</summary>
    string? Read(string output);
}

/// <summary>macOS: the login keychain, through /usr/bin/security.</summary>
public sealed class MacKeychain(string name) : ISecretCommand
{
    public string Program => "/usr/bin/security";

    // "security -i" reads commands from its input, which keeps the secret off the command line.
    public (string[] Arguments, string? Input) Save(string secret) =>
        (["-i"], $"add-generic-password -U -s \"{name}\" -a \"{Environment.UserName}\" -X {Convert.ToHexString(Encoding.UTF8.GetBytes(secret))}\n");

    public string[] Load => ["find-generic-password", "-s", name, "-a", Environment.UserName, "-w"];
    public string[] Delete => ["delete-generic-password", "-s", name, "-a", Environment.UserName];

    /// <summary>What was stored as hex comes back as hex when it is not plain printable text; either way it is ours.</summary>
    public string? Read(string output)
    {
        var text = output.Trim();
        if (text.Length == 0)
            return null;
        if (text.Length % 2 == 0 && text.All(Uri.IsHexDigit))
        {
            try
            {
                return Encoding.UTF8.GetString(Convert.FromHexString(text));
            }
            catch (FormatException)
            {
            }
        }
        return text;
    }
}

/// <summary>Linux: the Secret Service (GNOME Keyring, KWallet), through secret-tool from libsecret.</summary>
public sealed class LinuxSecretService(string name) : ISecretCommand
{
    public string Program => "secret-tool";
    public (string[] Arguments, string? Input) Save(string secret) => (["store", "--label=" + name, "application", name], secret);
    public string[] Load => ["lookup", "application", name];
    public string[] Delete => ["clear", "application", name];
    public string? Read(string output) => output.Length == 0 ? null : output.TrimEnd('\n');
}

/// <summary>A store that asks a command-line tool. Where the tool is missing there is no store.</summary>
public sealed class CommandCredentialStore(ISecretCommand command) : ICredentialStore
{
    private bool? _available;

    public bool IsAvailable => _available ??= Exists(command.Program);

    public string? Load()
    {
        if (!IsAvailable)
            return null;
        var (exitCode, output) = Run(command.Load, null);
        return exitCode == 0 ? command.Read(output) : null;
    }

    public void Save(string secret)
    {
        if (!IsAvailable)
            throw new IOException($"This computer has no {command.Program} to keep the sign-in with.");
        var (arguments, input) = command.Save(secret);
        if (Run(arguments, input).ExitCode != 0)
            throw new IOException("The system's keyring did not keep the sign-in.");
    }

    public void Delete()
    {
        if (IsAvailable)
            Run(command.Delete, null);
    }

    private (int ExitCode, string Output) Run(string[] arguments, string? input)
    {
        try
        {
            var start = new ProcessStartInfo(command.Program)
            {
                UseShellExecute = false,
                RedirectStandardInput = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                CreateNoWindow = true,
            };
            foreach (var argument in arguments)
                start.ArgumentList.Add(argument);
            using var process = Process.Start(start) ?? throw new IOException("The keyring tool did not start.");
            if (input is not null)
                process.StandardInput.Write(input);
            process.StandardInput.Close();
            var output = process.StandardOutput.ReadToEndAsync();
            _ = process.StandardError.ReadToEndAsync();
            // A locked keyring asks the player for its password; one that never answers is treated as absent.
            if (!process.WaitForExit(TimeSpan.FromSeconds(60)))
            {
                process.Kill(entireProcessTree: true);
                return (-1, "");
            }
            return (process.ExitCode, output.GetAwaiter().GetResult());
        }
        catch (Exception e) when (e is Win32Exception or InvalidOperationException)
        {
            throw new IOException("The keyring tool could not be run.", e);
        }
    }

    private static bool Exists(string program)
    {
        if (Path.IsPathRooted(program))
            return File.Exists(program);
        return (Environment.GetEnvironmentVariable("PATH") ?? "")
            .Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries)
            .Any(folder => File.Exists(Path.Combine(folder, program)));
    }
}
