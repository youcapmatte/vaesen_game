using Newtonsoft.Json;

namespace Vaesen.Framework.Voice.Models;

public sealed class JoinVoiceRequest
{
    [JsonProperty("characterId")]
    public string? CharacterId { get; set; }
}

/// <summary>What a game client needs to join the voice room of the instance its character is in.</summary>
public sealed class VoiceJoin
{
    /// <summary>The LiveKit server.</summary>
    [JsonProperty("url")]
    public string Url { get; set; } = "";

    /// <summary>A LiveKit access token for <see cref="Room"/>, as <see cref="Identity"/>.</summary>
    [JsonProperty("token")]
    public string Token { get; set; } = "";

    /// <summary>The room: the instance's name, e.g. "gyllencreutz-guild-{guid}".</summary>
    [JsonProperty("room")]
    public string Room { get; set; } = "";

    /// <summary>Who the client is in the room: its character's id. Game clients find the speaker's character by it.</summary>
    [JsonProperty("identity")]
    public string Identity { get; set; } = "";
}

public enum JoinVoiceStatus
{
    Ready,
    NotConfigured,
    CharacterNotFound,
    NotYourCharacter,
    NotInWorld,
}

public sealed record JoinVoiceResult(JoinVoiceStatus Status, VoiceJoin? Join = null);
