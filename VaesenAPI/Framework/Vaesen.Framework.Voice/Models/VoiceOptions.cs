namespace Vaesen.Framework.Voice.Models;

/// <summary>The "Voice" configuration section: the LiveKit server that carries in-game voice.</summary>
public sealed class VoiceOptions
{
    public const string SectionName = "Voice";

    /// <summary>The LiveKit server as game clients reach it, e.g. "ws://127.0.0.1:7880" or "wss://xxxx.livekit.cloud".</summary>
    public string Url { get; set; } = "";

    public string ApiKey { get; set; } = "";

    /// <summary>Signs join tokens (HS256, so at least 32 characters). Server side only.</summary>
    public string ApiSecret { get; set; } = "";

    /// <summary>How long a join token is good for joining. Once in the room, a client stays until it leaves.</summary>
    public TimeSpan TokenLifetime { get; set; } = TimeSpan.FromMinutes(10);

    public bool IsConfigured => Url.Length > 0 && ApiKey.Length > 0 && ApiSecret.Length > 0;
}
