using Amazon.DynamoDBv2;
using Microsoft.Extensions.Options;
using Vaesen.Framework.Core.Models;

namespace Vaesen.Framework.Core.Data;

/// <summary>Persistence for the one <see cref="Config{T}"/> document of a type, so services can be tested without DynamoDB.</summary>
public interface IConfigStore<T> where T : class, new()
{
    /// <summary>The stored document, or null if it was never saved.</summary>
    Task<Config<T>?> GetAsync(CancellationToken cancellationToken = default);

    /// <summary>
    /// Creates the document (its Version is 0) or stores changes to it. Fails with <see cref="ErrorCodes.Conflict"/>
    /// if someone else saved it first.
    /// </summary>
    Task<ItemAction<Config<T>>> SaveAsync(Config<T> config, CancellationToken cancellationToken = default);
}

/// <summary>
/// Configs in the Vaesen table:
///   config-{type} / ITEM          the document, e.g. config-gameversion
/// </summary>
public class ConfigRepository<T> : BaseRepository<Config<T>>, IConfigStore<T> where T : class, new()
{
    public ConfigRepository(IAmazonDynamoDB dynamoDb, IOptions<DataServiceOptions> options, TimeProvider timeProvider)
        : base(dynamoDb, options, timeProvider)
    {
    }

    protected override string TypeName => $"Config<{typeof(T).Name}>";

    public Task<Config<T>?> GetAsync(CancellationToken cancellationToken = default) =>
        GetItemAsync(Config<T>.FixedId, cancellationToken);

    public Task<ItemAction<Config<T>>> SaveAsync(Config<T> config, CancellationToken cancellationToken = default) =>
        config.Version == 0 ? CreateItemAsync(config, cancellationToken) : UpdateItemAsync(config, cancellationToken);
}
