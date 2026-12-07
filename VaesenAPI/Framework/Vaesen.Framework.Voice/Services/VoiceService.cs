using System.Security.Claims;
using System.Text;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;
using Vaesen.Framework.Common.Models;
using Vaesen.Framework.Common.Repositorys;
using Vaesen.Framework.Voice.Models;

namespace Vaesen.Framework.Voice.Services;

/// <summary>
/// In-game voice (LiveKit): one room per world instance. A player gets a token for the room of the instance their
/// character is in, as that character. Who hears whom within the room is the game's business (see Docs/NPC-Dialogue.md).
/// </summary>
public sealed class VoiceService(
    IOptions<VoiceOptions> options,
    ICharacterStore characters,
    IGuildStore guilds,
    TimeProvider timeProvider)
{
    public async Task<JoinVoiceResult> JoinAsync(string accountId, string characterId, CancellationToken cancellationToken)
    {
        if (!options.Value.IsConfigured)
        {
            return new JoinVoiceResult(JoinVoiceStatus.NotConfigured);
        }

        var character = Character.IsValidId<Character>(characterId)
            ? await characters.GetAsync(characterId, cancellationToken).ConfigureAwait(false)
            : null;
        if (character is null)
        {
            return new JoinVoiceResult(JoinVoiceStatus.CharacterNotFound);
        }

        var guild = await guilds.GetAsync(character.GuildId, cancellationToken).ConfigureAwait(false);
        if (guild is null || !string.Equals(guild.GetPlayerOf(character.Id), accountId, StringComparison.Ordinal))
        {
            return new JoinVoiceResult(JoinVoiceStatus.NotYourCharacter);
        }

        // The room is the instance the character entered and hasn't left: nobody gets a token for a room they aren't in.
        if (character.LastLocation is not { LeftAt: null, SessionName.Length: > 0 } location)
        {
            return new JoinVoiceResult(JoinVoiceStatus.NotInWorld);
        }

        return new JoinVoiceResult(JoinVoiceStatus.Ready, new VoiceJoin
        {
            Url = options.Value.Url,
            Token = CreateToken(character.Id, character.Name, location.SessionName),
            Room = location.SessionName,
            Identity = character.Id,
        });
    }

    /// <summary>A LiveKit access token: HS256 with the API secret, the API key as issuer, grants under "video".</summary>
    private string CreateToken(string identity, string name, string room)
    {
        var now = timeProvider.GetUtcNow().UtcDateTime;
        return new JsonWebTokenHandler().CreateToken(new SecurityTokenDescriptor
        {
            Issuer = options.Value.ApiKey,
            Subject = new ClaimsIdentity([new Claim("sub", identity)]),
            Claims = new Dictionary<string, object>
            {
                ["name"] = name,
                ["video"] = new Dictionary<string, object>
                {
                    ["room"] = room,
                    ["roomJoin"] = true,
                    ["canPublish"] = true,
                    ["canSubscribe"] = true,
                    ["canPublishData"] = true,
                },
            },
            NotBefore = now,
            IssuedAt = now,
            Expires = now + options.Value.TokenLifetime,
            SigningCredentials = new SigningCredentials(new SymmetricSecurityKey(Encoding.UTF8.GetBytes(options.Value.ApiSecret)), SecurityAlgorithms.HmacSha256),
        });
    }
}
