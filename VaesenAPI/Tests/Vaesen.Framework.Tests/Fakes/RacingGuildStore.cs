using Vaesen.Framework.Common.Models;
using Vaesen.Framework.Common.Repositorys;
using Vaesen.Framework.Core.Models;

namespace Vaesen.Framework.Tests.Fakes;

/// <summary>
/// A guild store in which someone else can get in first: <see cref="BeforeNextSave"/> runs once, between a caller
/// reading the guild and saving it, so the caller's save meets a newer version. Everything else goes to the real store.
/// </summary>
public sealed class RacingGuildStore(IGuildStore inner) : IGuildStore
{
    public Func<Task>? BeforeNextSave { get; set; }

    public async Task<ResultBase> SaveAsync(Guild guild, IReadOnlyList<Account> changedAccounts, CancellationToken cancellationToken = default)
    {
        var first = BeforeNextSave;
        BeforeNextSave = null;
        if (first is not null)
        {
            await first().ConfigureAwait(false);
        }

        return await inner.SaveAsync(guild, changedAccounts, cancellationToken).ConfigureAwait(false);
    }

    public Task<Guild?> GetAsync(string guildId, CancellationToken cancellationToken = default) =>
        inner.GetAsync(guildId, cancellationToken);

    public Task<Guild?> GetByNameAsync(string name, CancellationToken cancellationToken = default) =>
        inner.GetByNameAsync(name, cancellationToken);

    public Task<IReadOnlyList<Guild>> GetManyAsync(IReadOnlyCollection<string> guildIds, CancellationToken cancellationToken = default) =>
        inner.GetManyAsync(guildIds, cancellationToken);

    public Task<ResultBase> CreateAsync(Guild guild, Account founder, CancellationToken cancellationToken = default) =>
        inner.CreateAsync(guild, founder, cancellationToken);

    public Task<ResultBase> CreateCharacterAsync(Guild guild, Character character, CancellationToken cancellationToken = default) =>
        inner.CreateCharacterAsync(guild, character, cancellationToken);

    public Task<ResultBase> DeleteCharacterAsync(Guild guild, Character character, CancellationToken cancellationToken = default) =>
        inner.DeleteCharacterAsync(guild, character, cancellationToken);

    public Task<ResultBase> DeleteAsync(Guild guild, IReadOnlyList<Character> characters, IReadOnlyList<Account> changedAccounts, CancellationToken cancellationToken = default) =>
        inner.DeleteAsync(guild, characters, changedAccounts, cancellationToken);
}
