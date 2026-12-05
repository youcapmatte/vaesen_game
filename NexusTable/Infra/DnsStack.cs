using Amazon.CDK;
using Amazon.CDK.AWS.Route53;
using Constructs;

namespace Nexus.Table.Infra;

/// <summary>
/// The hosted zone for the Nexus Table's subdomain (nexus.norse.games). norse.games itself stays at Namecheap,
/// which delegates this subdomain with four NS records: the NameServers output below.
/// The game's download site (nexus-game.norse.games) is a sibling of it, not inside it, so it gets a zone of its
/// own, delegated the same way: the GameNameServers output.
/// </summary>
public sealed class DnsStack : Stack
{
    public IPublicHostedZone Zone { get; }

    /// <summary>The zone of the download site's host name; null when no gameDomain is set.</summary>
    public IPublicHostedZone? GameZone { get; }

    public DnsStack(Construct scope, string id, DeploySettings settings, IStackProps props)
        : base(scope, id, props)
    {
        var zone = new PublicHostedZone(this, "Zone", new PublicHostedZoneProps
        {
            ZoneName = settings.Domain,
            Comment = "Nexus Table. Delegated from Namecheap (norse.games) with NS records.",
        });

        // Deleting the zone would break the delegation at Namecheap, and a new zone gets new name servers.
        zone.ApplyRemovalPolicy(RemovalPolicy.RETAIN);
        Zone = zone;

        new CfnOutput(this, "NameServers", new CfnOutputProps
        {
            Value = Fn.Join(" ", zone.HostedZoneNameServers!),
            Description = $"Add each as an NS record for \"{settings.Domain.Split('.')[0]}\" at Namecheap.",
        });

        if (settings.GameDomain is null)
        {
            return;
        }

        var gameZone = new PublicHostedZone(this, "GameZone", new PublicHostedZoneProps
        {
            ZoneName = settings.GameDomain,
            Comment = "Vaesen download site. Delegated from Namecheap (norse.games) with NS records.",
        });
        gameZone.ApplyRemovalPolicy(RemovalPolicy.RETAIN);
        GameZone = gameZone;

        new CfnOutput(this, "GameNameServers", new CfnOutputProps
        {
            Value = Fn.Join(" ", gameZone.HostedZoneNameServers!),
            Description = $"Add each as an NS record for \"{settings.GameDomain.Split('.')[0]}\" at Namecheap.",
        });
    }
}
