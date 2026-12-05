using Amazon.GameLift;
using Amazon.GameLift.Model;
using Microsoft.Extensions.Options;
using Vaesen.Framework.GameLift.Models;

namespace Vaesen.Framework.GameLift.Services;

public sealed class AwsGameLiftGateway(IAmazonGameLift gameLift, IOptions<SessionsOptions> options) : IGameLiftGateway
{
    /// <summary>Game property keys the Unreal server reads in OnStartGameSession.</summary>
    public const string WorldIdProperty = "worldId";
    public const string MapProperty = "map";
    public const string GuildIdProperty = "guildId";

    /// <summary>The mystery played in the instance, for the level of a case.</summary>
    public const string MysteryIdProperty = "mysteryId";

    private GameLiftOptions GameLift => options.Value.GameLift;

    public async Task<GameSessionInfo?> FindWorldSessionAsync(string sessionName, CancellationToken cancellationToken)
    {
        string? nextToken = null;
        do
        {
            var response = await gameLift.DescribeGameSessionsAsync(new DescribeGameSessionsRequest
            {
                FleetId = NullIfEmpty(GameLift.FleetId),
                AliasId = NullIfEmpty(GameLift.AliasId),
                Location = NullIfEmpty(GameLift.Location),
                NextToken = nextToken,
            }, cancellationToken);

            // AWS SDK v4 returns null (not an empty list) when there are no sessions.
            var match = (response.GameSessions ?? []).FirstOrDefault(s =>
                s.Name == sessionName &&
                (s.Status == GameSessionStatus.ACTIVE || s.Status == GameSessionStatus.ACTIVATING));
            if (match is not null)
            {
                return ToInfo(match);
            }

            nextToken = response.NextToken;
        } while (!string.IsNullOrEmpty(nextToken));

        return null;
    }

    public async Task<GameSessionInfo> CreateWorldSessionAsync(WorldDefinition world, string sessionName, string? guildId, CancellationToken cancellationToken)
    {
        List<GameProperty> properties =
        [
            new GameProperty { Key = WorldIdProperty, Value = world.Id },
            new GameProperty { Key = MapProperty, Value = world.Map },
        ];
        if (!string.IsNullOrEmpty(guildId))
        {
            properties.Add(new GameProperty { Key = GuildIdProperty, Value = guildId });
        }

        if (!string.IsNullOrEmpty(world.MysteryId))
        {
            properties.Add(new GameProperty { Key = MysteryIdProperty, Value = world.MysteryId });
        }

        var response = await gameLift.CreateGameSessionAsync(new CreateGameSessionRequest
        {
            FleetId = NullIfEmpty(GameLift.FleetId),
            AliasId = NullIfEmpty(GameLift.AliasId),
            Location = NullIfEmpty(GameLift.Location),
            Name = sessionName,
            MaximumPlayerSessionCount = world.MaxPlayers,
            GameProperties = properties,
        }, cancellationToken);

        return ToInfo(response.GameSession);
    }

    public async Task<PlayerSessionInfo?> CreatePlayerSessionAsync(string gameSessionId, string playerId, CancellationToken cancellationToken)
    {
        try
        {
            var response = await gameLift.CreatePlayerSessionAsync(new CreatePlayerSessionRequest
            {
                GameSessionId = gameSessionId,
                PlayerId = playerId,
            }, cancellationToken);

            var session = response.PlayerSession;
            return new PlayerSessionInfo(session.PlayerSessionId, session.IpAddress, session.DnsName, session.Port ?? 0);
        }
        catch (GameSessionFullException)
        {
            return null;
        }
    }

    private static GameSessionInfo ToInfo(GameSession session) => new(
        session.GameSessionId,
        session.Status == GameSessionStatus.ACTIVE ? GameSessionState.Active : GameSessionState.Activating,
        session.IpAddress,
        session.DnsName,
        session.Port ?? 0);

    private static string? NullIfEmpty(string? value) => string.IsNullOrWhiteSpace(value) ? null : value;
}
