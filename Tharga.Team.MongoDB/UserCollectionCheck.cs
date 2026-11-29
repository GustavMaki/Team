using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using MongoDB.Driver;
using Tharga.MongoDB;
using Tharga.MongoDB.Disk;

namespace Tharga.Team.MongoDB;

/// <summary>
/// Opens the user collection at startup and reports an index on it that could not be created (Tharga/Team#587).
/// </summary>
/// <remarks>
/// <b>Opening it creates it.</b> The collection is created on first access with its indexes (<see cref="UserRepositoryCollection{TUserEntity}.CreateCollectionStrategy"/>),
/// so on a fresh database the unique <c>Identity</c> index exists before the first sign-in rather than being raced by it.
/// <para>
/// <b>A failed <c>Identity</c> index is an error.</b> Concurrent first sign-ins rely on it to add one user, not several
/// (Tharga/Team#65). It fails when the collection already holds duplicates, and stays failed until they are removed, which
/// otherwise shows only in the index-assurance log.
/// </para>
/// <para>
/// <b>Failure here is not a failure</b>, as with <see cref="SupportCollectionWarmUp"/>: a database briefly unreachable at
/// startup must not stop the host, so a failing check is logged at debug, and the work runs on a background task.
/// </para>
/// </remarks>
internal sealed class UserCollectionCheck<TUserEntity>(
    IServiceScopeFactory scopeFactory,
    ILogger<UserCollectionCheck<TUserEntity>> logger = null) : IHostedService
    where TUserEntity : EntityBase, IUser
{
    /// <summary>The name of the unique index <see cref="UserRepositoryCollection{TUserEntity}"/> declares on <c>Identity</c>.</summary>
    internal const string IdentityIndexName = "Identity";

    public Task StartAsync(CancellationToken cancellationToken)
    {
        _ = Task.Run(() => CheckAsync(cancellationToken), CancellationToken.None);

        return Task.CompletedTask;
    }

    public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;

    internal async Task CheckAsync(CancellationToken cancellationToken)
    {
        try
        {
            using var scope = scopeFactory.CreateScope();
            using var access = Tharga.Team.Service.TeamAccess.Unchecked("User collection check at start-up: opens the collection to create its indexes, with no caller to authorize.");

            var collection = scope.ServiceProvider.GetService<IUserRepositoryCollection<TUserEntity>>();
            if (collection == null) return;

            // A read that matches nothing is enough to open the collection. FirstOrDefault, so rows that share the empty
            // identity cannot make the check itself throw.
            await collection.GetOneAsync(Builders<TUserEntity>.Filter.Eq(x => x.Identity, string.Empty), OneOption<TUserEntity>.FirstOrDefault, cancellationToken);

            var collectionName = (collection as DiskRepositoryCollectionBase<TUserEntity>)?.CollectionName ?? "user";
            foreach (var failure in collection.GetFailedIndices() ?? [])
            {
                if (failure.Name == IdentityIndexName)
                {
                    logger?.LogError(
                        "The unique Identity index on the {Collection} collection could not be created: {Error}. The collection most likely holds several users with the same identity. "
                        + "Remove the extra rows and restart; until then concurrent first sign-ins can add duplicate users (Tharga/Team#587).",
                        collectionName, failure.LastErrorMessage);
                }
                else
                {
                    logger?.LogError("The index {Index} on the {Collection} collection could not be created: {Error}.", failure.Name, collectionName, failure.LastErrorMessage);
                }
            }

            logger?.LogDebug("The {Collection} collection is open.", collectionName);
        }
        catch (Exception e)
        {
            logger?.LogDebug(e, "Opening the user collection at startup failed. The first sign-in opens it instead.");
        }
    }
}
