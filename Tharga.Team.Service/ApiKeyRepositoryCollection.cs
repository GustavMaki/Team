using Microsoft.Extensions.Logging;
using MongoDB.Driver;
using Tharga.MongoDB;
using Tharga.MongoDB.Configuration;
using Tharga.MongoDB.Disk;

namespace Tharga.Team.Service;

internal class ApiKeyRepositoryCollection : DiskRepositoryCollectionBase<ApiKeyEntity>, IApiKeyRepositoryCollection
{
    public ApiKeyRepositoryCollection(IMongoDbServiceFactory mongoDbServiceFactory, ILogger<ApiKeyRepositoryCollection> logger)
        : base(mongoDbServiceFactory, logger)
    {
    }

    public override string CollectionName => "ApiKey";

    /// <summary>Created on first access, so its unique index exists before anything writes to it (Tharga/Team#587).</summary>
    public override CreateStrategy CreateCollectionStrategy => CreateStrategy.CreateOnGet;

    public override IEnumerable<CreateIndexModel<ApiKeyEntity>> Indices =>
    [
        new(Builders<ApiKeyEntity>.IndexKeys.Ascending(x => x.Key), new CreateIndexOptions { Unique = true, Name = nameof(ApiKeyEntity.Key) }),
        new(Builders<ApiKeyEntity>.IndexKeys.Ascending(x => x.ApiKeyHash), new CreateIndexOptions { Unique = true, Name = nameof(ApiKeyEntity.ApiKeyHash) }),
        new(Builders<ApiKeyEntity>.IndexKeys.Ascending(x => x.ApiKeyPrefix), new CreateIndexOptions { Sparse = true, Name = nameof(ApiKeyEntity.ApiKeyPrefix) })
    ];
}
