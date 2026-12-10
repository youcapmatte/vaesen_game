using System.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices;

namespace NorseGames.Launcher.Core;

/// <summary>
/// How long nobody has touched the computer's keyboard or mouse, in any program. Windows and macOS always know.
/// On Linux an X11 session knows, and GNOME on Wayland; elsewhere the answer is null.
/// </summary>
public static class UserIdle
{
    private static long _askedGnome;
    private static TimeSpan? _gnomeSaid;

    public static TimeSpan? Get()
    {
        try
        {
            if (OperatingSystem.IsWindows())
                return Windows();
            if (OperatingSystem.IsMacOS())
                return TimeSpan.FromSeconds(CGEventSourceSecondsSinceLastEventType(0, uint.MaxValue));
            // Under Wayland, X11 only hears of what is done in X11 windows: its answer would be wrong.
            return Environment.GetEnvironmentVariable("WAYLAND_DISPLAY") is { Length: > 0 } ? Gnome() : X11();
        }
        catch (Exception e) when (e is DllNotFoundException or EntryPointNotFoundException or OverflowException or ArgumentException)
        {
            return null;
        }
    }

    private static TimeSpan? Windows()
    {
        var info = new LastInputInfo { Size = (uint)Marshal.SizeOf<LastInputInfo>() };
        // Both count milliseconds since the computer started and begin again at zero after 49 days; their difference does not.
        return GetLastInputInfo(ref info) ? TimeSpan.FromMilliseconds(unchecked((uint)Environment.TickCount - info.Time)) : null;
    }

    private static TimeSpan? X11()
    {
        var display = XOpenDisplay(null);
        if (display == IntPtr.Zero)
            return null;
        try
        {
            if (XScreenSaverQueryExtension(display, out _, out _) == 0)
                return null;
            var info = XScreenSaverAllocInfo();
            if (info == IntPtr.Zero)
                return null;
            try
            {
                return XScreenSaverQueryInfo(display, XDefaultRootWindow(display), info) != 0
                    ? TimeSpan.FromMilliseconds((ulong)Marshal.PtrToStructure<XScreenSaverInfo>(info).Idle)
                    : null;
            }
            finally
            {
                XFree(info);
            }
        }
        finally
        {
            XCloseDisplay(display);
        }
    }

    /// <summary>Asks GNOME over D-Bus with the tool that comes with it, every few seconds at most.</summary>
    private static TimeSpan? Gnome()
    {
        if (_askedGnome != 0 && Stopwatch.GetElapsedTime(_askedGnome) < TimeSpan.FromSeconds(5))
            return _gnomeSaid;
        _askedGnome = Stopwatch.GetTimestamp();
        return _gnomeSaid = Ask();

        static TimeSpan? Ask()
        {
            try
            {
                using var process = Process.Start(new ProcessStartInfo("gdbus")
                {
                    ArgumentList =
                    {
                        "call", "--session", "--timeout", "1", "--dest", "org.gnome.Mutter.IdleMonitor",
                        "--object-path", "/org/gnome/Mutter/IdleMonitor/Core", "--method", "org.gnome.Mutter.IdleMonitor.GetIdletime",
                    },
                    RedirectStandardOutput = true,
                    RedirectStandardError = true,
                    UseShellExecute = false,
                });
                if (process is null)
                    return null;
                if (!process.WaitForExit(1500))
                {
                    process.Kill();
                    return null;
                }
                return process.ExitCode == 0 ? ParseGnome(process.StandardOutput.ReadToEnd()) : null;
            }
            catch (Exception e) when (e is System.ComponentModel.Win32Exception or InvalidOperationException or IOException)
            {
                return null;
            }
        }
    }

    /// <summary>"(uint64 1234,)" is 1234 milliseconds.</summary>
    public static TimeSpan? ParseGnome(string answer)
    {
        var number = answer.Trim().TrimStart('(').TrimEnd(')').TrimEnd(',').Split(' ')[^1];
        return ulong.TryParse(number, NumberStyles.None, CultureInfo.InvariantCulture, out var milliseconds) ? TimeSpan.FromMilliseconds(milliseconds) : null;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct LastInputInfo
    {
        public uint Size;
        public uint Time;
    }

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetLastInputInfo(ref LastInputInfo info);

    [DllImport("/System/Library/Frameworks/ApplicationServices.framework/ApplicationServices")]
    private static extern double CGEventSourceSecondsSinceLastEventType(int state, uint eventType);

    [StructLayout(LayoutKind.Sequential)]
    private struct XScreenSaverInfo
    {
        public nuint Window;
        public int State;
        public int Kind;
        public nuint TilOrSince;
        public nuint Idle;
        public nuint EventMask;
    }

    [DllImport("libX11.so.6")]
    private static extern IntPtr XOpenDisplay([MarshalAs(UnmanagedType.LPStr)] string? name);

    [DllImport("libX11.so.6")]
    private static extern int XCloseDisplay(IntPtr display);

    [DllImport("libX11.so.6")]
    private static extern nuint XDefaultRootWindow(IntPtr display);

    [DllImport("libX11.so.6")]
    private static extern int XFree(IntPtr data);

    [DllImport("libXss.so.1")]
    private static extern int XScreenSaverQueryExtension(IntPtr display, out int eventBase, out int errorBase);

    [DllImport("libXss.so.1")]
    private static extern IntPtr XScreenSaverAllocInfo();

    [DllImport("libXss.so.1")]
    private static extern int XScreenSaverQueryInfo(IntPtr display, nuint drawable, IntPtr info);
}
