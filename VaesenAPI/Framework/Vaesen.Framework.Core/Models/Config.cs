using Newtonsoft.Json;

namespace Vaesen.Framework.Core.Models;

/// <summary>
/// A settings document of which there is exactly one, e.g. <c>Config&lt;GameVersion&gt;</c>. Unlike other models its id
/// is fixed, "config-{lowercase type name}" (<c>config-gameversion</c>), so it can be read without looking it up.
/// </summary>
public class Config<T> : BaseCore where T : class, new()
{
    public Config()
    {
        Id = FixedId;
    }

    public static string FixedId { get; } = $"config-{NormalizePrefix(typeof(T).Name)}";

    [JsonProperty("value")]
    public T Value { get; set; } = new();
}
