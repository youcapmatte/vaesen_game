using Vaesen.Framework.Mystery.Models;

namespace Vaesen.Framework.Mystery.Knowledge;

public static class AccessRequirementReader
{
    /// <summary>The skill of a "roll:skill" requirement, or null for any other requirement.</summary>
    public static string? RollOf(string requirement) =>
        AccessRequirement.Parse(requirement) is { Kind: AccessRequirement.Roll } roll ? roll.Value : null;
}
