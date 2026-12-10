using Microsoft.Extensions.Options;
using Vaesen.Framework.Common.Models;
using Vaesen.Framework.Common.Repositorys;
using Vaesen.Framework.Core.Models;

namespace Vaesen.Framework.Common.Services;

/// <summary>Reading, changing and deleting characters. Creating one happens in its guild (<see cref="IGuildService.CreateCharacterAsync"/>).</summary>
public interface ICharacterService
{
    /// <summary>The classes a character can have.</summary>
    IReadOnlyList<string> GetClasses();

    Task<ResultBase<Character>> GetAsync(string characterId, CancellationToken cancellationToken = default);

    Task<ResultBase<Character>> GetByNameAsync(string name, CancellationToken cancellationToken = default);

    /// <summary>Changes first/last name (which renames the character), class and health.</summary>
    Task<ResultBase<Character>> UpdateAsync(string characterId, UpdateCharacterRequest request, CancellationToken cancellationToken = default);

    /// <summary>Deletes the character: it leaves its guild, whoever played it stops, and its name becomes free again.</summary>
    Task<ResultBase<Character>> DeleteAsync(string characterId, CancellationToken cancellationToken = default);

    /// <summary>
    /// Saves what the character carries, wears and has on its quick keys, as the game server reports it. Whatever was
    /// saved before is replaced.
    /// </summary>
    Task<ResultBase<Character>> SaveInventoryAsync(string characterId, CharacterInventory inventory, CancellationToken cancellationToken = default);

    /// <summary>The injuries a character has now, from the game server: in place of those it had.</summary>
    Task<ResultBase<Character>> SaveInjuriesAsync(string characterId, IReadOnlyList<CharacterInjury> injuries, CancellationToken cancellationToken = default);
}

public sealed class CharacterService : ICharacterService
{
    private readonly ICharacterStore _characters;
    private readonly IGuildStore _guilds;
    private readonly IOptions<CharacterOptions> _options;

    public CharacterService(ICharacterStore characters, IGuildStore guilds, IOptions<CharacterOptions> options)
    {
        _characters = characters;
        _guilds = guilds;
        _options = options;
    }

    public IReadOnlyList<string> GetClasses() => _options.Value.EffectiveClasses;

    public async Task<ResultBase<Character>> SaveInventoryAsync(string characterId, CharacterInventory inventory, CancellationToken cancellationToken = default)
    {
        var ret = new ResultBase<Character>();
        ArgumentNullException.ThrowIfNull(inventory);
        var stacks = inventory.Carried.Sum(s => 1 + (s.Contents?.Count ?? 0));
        if (stacks > CharacterInventory.MaxStacks || inventory.Equipped.Count > 32 || inventory.QuickSlots.Count > 16
            || inventory.Carried.Concat(inventory.Carried.SelectMany(s => s.Contents ?? [])).Any(s => string.IsNullOrWhiteSpace(s.Item) || s.Item.Length > 300 || s.Quantity < 1)
            || inventory.Equipped.Any(e => string.IsNullOrWhiteSpace(e.Item) || string.IsNullOrWhiteSpace(e.Slot)))
        {
            return ret.Fail("That is not an inventory that can be saved.", ErrorCodes.Invalid);
        }

        // Where the character is can be saved at the same moment (it travels, it leaves): on a conflict, read again.
        for (var attempt = 0; attempt < 4; attempt++)
        {
            var loaded = await GetAsync(characterId, cancellationToken).ConfigureAwait(false);
            if (!loaded.Success)
            {
                return loaded;
            }

            var character = loaded.Result!;
            character.Inventory = inventory;
            var saved = await _characters.UpdateAsync(character, character.Name, cancellationToken).ConfigureAwait(false);
            if (saved.Success)
            {
                return ret.Ok(character);
            }

            if (saved.ErrorCode != ErrorCodes.Conflict)
            {
                return ret.Fail(saved.ErrorMessage, saved.ErrorCode);
            }
        }

        return ret.Fail("The character kept changing; its inventory was not saved.", ErrorCodes.Conflict);
    }

    public async Task<ResultBase<Character>> SaveInjuriesAsync(string characterId, IReadOnlyList<CharacterInjury> injuries, CancellationToken cancellationToken = default)
    {
        var ret = new ResultBase<Character>();
        ArgumentNullException.ThrowIfNull(injuries);
        if (injuries.Count > CharacterInjury.MaxInjuries
            || injuries.Any(i => i is null || string.IsNullOrWhiteSpace(i.InjuryDefinitionId) || i.InjuryDefinitionId.Length > 100
                || (i.Location?.Length ?? 0) > 100 || (i.Severity?.Length ?? 0) > 40 || (i.AppliedAtMysteryId?.Length ?? 0) > 200
                || !double.IsFinite(i.RemainingHealTime) || i.RemainingHealTime < 0 || !double.IsFinite(i.WorsensIn) || i.WorsensIn < 0))
        {
            return ret.Fail("Those are not injuries that can be saved.", ErrorCodes.Invalid);
        }

        // Its inventory or where it is can be saved at the same moment: on a conflict, read again.
        for (var attempt = 0; attempt < 4; attempt++)
        {
            var loaded = await GetAsync(characterId, cancellationToken).ConfigureAwait(false);
            if (!loaded.Success)
            {
                return loaded;
            }

            var character = loaded.Result!;
            character.Injuries = injuries.Count > 0 ? [.. injuries] : null;
            character.InjuriesSavedAt = DateTime.UtcNow;
            var saved = await _characters.UpdateAsync(character, character.Name, cancellationToken).ConfigureAwait(false);
            if (saved.Success)
            {
                return ret.Ok(character);
            }

            if (saved.ErrorCode != ErrorCodes.Conflict)
            {
                return ret.Fail(saved.ErrorMessage, saved.ErrorCode);
            }
        }

        return ret.Fail("The character kept changing; its injuries were not saved.", ErrorCodes.Conflict);
    }

    public async Task<ResultBase<Character>> GetAsync(string characterId, CancellationToken cancellationToken = default)
    {
        if (!Character.IsValidId<Character>(characterId))
        {
            return new ResultBase<Character>().Fail("Not a character id (expected 'character-{guid}').", ErrorCodes.Invalid);
        }

        return Found(await _characters.GetAsync(characterId, cancellationToken).ConfigureAwait(false));
    }

    public async Task<ResultBase<Character>> GetByNameAsync(string name, CancellationToken cancellationToken = default) =>
        Found(await _characters.GetByNameAsync(name, cancellationToken).ConfigureAwait(false));

    public async Task<ResultBase<Character>> UpdateAsync(string characterId, UpdateCharacterRequest request, CancellationToken cancellationToken = default)
    {
        var ret = new ResultBase<Character>();
        var loaded = await GetAsync(characterId, cancellationToken).ConfigureAwait(false);
        if (!loaded.Success)
        {
            return loaded;
        }

        var character = loaded.Result!;

        // Null means "keep". First and last name can't be cleared; an empty class clears it.
        var firstName = request?.FirstName is null ? character.FirstName : CharacterRules.Clean(request.FirstName);
        var lastName = request?.LastName is null ? character.LastName : CharacterRules.Clean(request.LastName);
        var characterClass = request?.Class is null ? character.Class : CharacterRules.Clean(request.Class);
        var healthPoints = request?.HealthPoints ?? character.HealthPoints;

        var invalid = CharacterRules.ValidatePersonName(firstName, "First name")
            ?? CharacterRules.ValidatePersonName(lastName, "Last name")
            ?? CharacterRules.ValidateClass(characterClass, GetClasses())
            ?? CharacterRules.ValidateHealthPoints(healthPoints)
            ?? CharacterRules.ValidateAttributes(request?.Attributes)
            ?? CharacterRules.ValidateSkills(request?.Skills);
        if (invalid is not null)
        {
            return ret.Fail(invalid, ErrorCodes.Invalid);
        }

        var previousName = character.Name;
        character.FirstName = firstName!;
        character.LastName = lastName!;
        character.Name = Character.FullName(firstName!, lastName!);
        character.Class = CharacterRules.NormalizeClass(characterClass, GetClasses());
        character.HealthPoints = healthPoints;
        character.Attributes = request?.Attributes ?? character.Attributes;
        foreach (var (skill, value) in request?.Skills ?? [])
        {
            (character.Skills ??= new Dictionary<string, int>(StringComparer.Ordinal))[skill] = value;
        }
        if (!string.IsNullOrWhiteSpace(request?.UpdatedByAccountId))
        {
            character.UpdatedBy = request.UpdatedByAccountId.Trim();
        }

        var saved = await _characters.UpdateAsync(character, previousName, cancellationToken).ConfigureAwait(false);
        return saved.Success ? ret.Ok(character) : ret.Fail(saved.ErrorMessage, saved.ErrorCode);
    }

    public async Task<ResultBase<Character>> DeleteAsync(string characterId, CancellationToken cancellationToken = default)
    {
        var ret = new ResultBase<Character>();
        var loaded = await GetAsync(characterId, cancellationToken).ConfigureAwait(false);
        if (!loaded.Success)
        {
            return loaded;
        }

        var character = loaded.Result!;
        var guild = await _guilds.GetAsync(character.GuildId, cancellationToken).ConfigureAwait(false);
        if (guild is null)
        {
            return ret.Fail("The character's guild doesn't exist.", ErrorCodes.NotFound);
        }

        guild.CharacterIds.RemoveAll(id => string.Equals(id, character.Id, StringComparison.Ordinal));
        guild.CharacterAssignments.RemoveAll(a => string.Equals(a.CharacterId, character.Id, StringComparison.Ordinal));

        var saved = await _guilds.DeleteCharacterAsync(guild, character, cancellationToken).ConfigureAwait(false);
        return saved.Success ? ret.Ok(character) : ret.Fail(saved.ErrorMessage, saved.ErrorCode);
    }

    private ResultBase<Character> Found(Character? character) =>
        character is null
            ? new ResultBase<Character>().Fail("Character not found.", ErrorCodes.NotFound)
            : new ResultBase<Character>().Ok(WithStats(character, _options.Value));

    /// <summary>A character made before attributes existed is read with what its class starts with.</summary>
    public static Character WithStats(Character character, CharacterOptions options)
    {
        var archetype = options.ArchetypeOf(character.Class);
        character.Attributes ??= archetype?.Attributes.Copy() ?? new CharacterAttributes();
        character.Skills ??= new Dictionary<string, int>(archetype?.Skills ?? [], StringComparer.Ordinal);
        return character;
    }
}
