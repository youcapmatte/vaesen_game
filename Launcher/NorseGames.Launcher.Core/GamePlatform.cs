namespace NorseGames.Launcher.Core;

public static class GamePlatform
{
    public const string Win64 = "Win64";
    public const string Mac = "Mac";
    public const string Linux = "Linux";

    /// <summary>The Unreal platform name of the machine the launcher runs on.</summary>
    public static string Current =>
        OperatingSystem.IsWindows() ? Win64 :
        OperatingSystem.IsMacOS() ? Mac :
        Linux;
}
