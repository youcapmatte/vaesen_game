namespace Vaesen.Framework.Core.Security;

/// <summary>
/// The "Access" configuration section. Until players sign in with Auth0, the deployed test API runs in the
/// Development environment (dev login, open back-office endpoints); the key keeps everyone but our own game builds
/// and tools out of it. The game sends it from ApiAccessKey in DefaultGame.ini.
/// </summary>
public sealed class AccessOptions
{
    public const string SectionName = "Access";

    /// <summary>Required in the X-Vaesen-Key header of every request when set. Empty (local development): no check.</summary>
    public string? Key { get; set; }
}
