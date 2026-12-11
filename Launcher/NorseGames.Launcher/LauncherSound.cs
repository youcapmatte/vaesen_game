using System.Diagnostics;
using System.Runtime.InteropServices;
using Avalonia.Platform;

namespace NorseGames.Launcher;

public enum LauncherSound
{
    /// <summary>A friend has written: a pop.</summary>
    Message,
    /// <summary>Something new behind the bell: a light bell.</summary>
    Notification,
}

/// <summary>
/// Plays the launcher's short sounds (made by Art/sounds.py) with what the system has: Windows itself, afplay on a
/// Mac, and on Linux the first player that is there. A computer that cannot play them stays silent.
/// </summary>
public static class SoundPlayer
{
    private static readonly Dictionary<LauncherSound, IntPtr> InMemory = [];
    private static readonly Dictionary<LauncherSound, string> OnDisk = [];

    /// <summary>Starts the sound and returns at once.</summary>
    public static void Play(LauncherSound sound)
    {
        try
        {
            if (OperatingSystem.IsWindows())
                PlaySound(Memory(sound), IntPtr.Zero, Async | NoDefault | FromMemory);
            else if (OperatingSystem.IsMacOS())
                Start("afplay", sound);
            else
                _ = Start("pw-play", sound) || Start("paplay", sound) || Start("aplay", sound, "-q");
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or DllNotFoundException)
        {
        }
    }

    public static byte[] Read(LauncherSound sound)
    {
        using var asset = AssetLoader.Open(new Uri($"avares://NorseGamesLauncher/Assets/Sounds/{sound.ToString().ToLowerInvariant()}.wav"));
        using var bytes = new MemoryStream();
        asset.CopyTo(bytes);
        return bytes.ToArray();
    }

    /// <summary>Windows reads the sound while it plays, so it stays where it is for as long as the launcher runs.</summary>
    private static IntPtr Memory(LauncherSound sound)
    {
        if (!InMemory.TryGetValue(sound, out var at))
        {
            var bytes = Read(sound);
            InMemory[sound] = at = Marshal.AllocHGlobal(bytes.Length);
            Marshal.Copy(bytes, 0, at, bytes.Length);
        }
        return at;
    }

    private static bool Start(string player, LauncherSound sound, params string[] options)
    {
        if (!OnDisk.TryGetValue(sound, out var path) || !File.Exists(path))
        {
            path = Path.Combine(Directory.CreateTempSubdirectory("norse-launcher-").FullName, sound + ".wav");
            File.WriteAllBytes(path, Read(sound));
            OnDisk[sound] = path;
        }
        try
        {
            using var process = Process.Start(new ProcessStartInfo(player, [.. options, path]) { UseShellExecute = false });
            return process is not null;
        }
        catch (System.ComponentModel.Win32Exception)
        {
            // Not on this computer.
            return false;
        }
    }

    private const uint Async = 0x1, NoDefault = 0x2, FromMemory = 0x4;

    [DllImport("winmm.dll", EntryPoint = "PlaySoundW")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool PlaySound(IntPtr sound, IntPtr module, uint flags);
}
