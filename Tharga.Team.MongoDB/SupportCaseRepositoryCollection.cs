using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using MongoDB.Bson;
using MongoDB.Driver;
using Tharga.MongoDB;
using Tharga.MongoDB.Configuration;
using Tharga.MongoDB.Disk;

namespace Tharga.Team.MongoDB;

public interface ISupportCaseRepositoryCollection : IDiskRepositoryCollection<SupportCaseEntity>;

/// <summary>
/// MongoDB collection for support cases. Default collection name <c>SupportCase</c> (override via
/// <see cref="ThargaTeamOptions.SupportCaseCollectionName"/>).
/// </summary>
/// <remarks>
/// The team index is not unique and leads on <see cref="SupportCaseEntity.TeamKey"/> rather than on the case
/// id, because every read is scoped by team — a case id alone never identifies a case. The case index is
/// unique on the pair for the same reason: two teams may not share one case id, and a lookup that forgot the
/// team would otherwise still find something.
/// </remarks>
public class SupportCaseRepositoryCollection : DiskRepositoryCollectionBase<SupportCaseEntity>, ISupportCaseRepositoryCollection
{
    private readonly string _collectionName;

    public SupportCaseRepositoryCollection(IMongoDbServiceFactory mongoDbServiceFactory, ILogger<SupportCaseRepositoryCollection> logger, IOptions<ThargaTeamOptions> options = null)
        : base(mongoDbServiceFactory, logger)
    {
        _collectionName = options?.Value.SupportCaseCollectionName ?? "SupportCase";
    }

    public override string CollectionName => _collectionName;

    /// <summary>Created on first access, so its unique index exists before anything writes to it (Tharga/Team#587).</summary>
    public override CreateStrategy CreateCollectionStrategy => CreateStrategy.CreateOnGet;

    public override IEnumerable<CreateIndexModel<SupportCaseEntity>> Indices =>
    [
        new(Builders<SupportCaseEntity>.IndexKeys
                .Ascending(x => x.TeamKey)
                .Ascending(x => x.CaseId),
            new CreateIndexOptions { Unique = true, Name = "TeamKey_CaseId" }),
        new(Builders<SupportCaseEntity>.IndexKeys
                .Ascending(x => x.TeamKey)
                .Ascending(x => x.AuthorIdentity)
                .Descending(x => x.CreatedAt),
            new CreateIndexOptions { Name = "TeamKey_Author_CreatedAt" }),
        // A token names one case across every team, and most cases have none, so the index holds only those that do.
        new(Builders<SupportCaseEntity>.IndexKeys.Ascending(x => x.TrackingToken),
            new CreateIndexOptions<SupportCaseEntity>
            {
                Unique = true,
                Name = "TrackingToken",
                PartialFilterExpression = Builders<SupportCaseEntity>.Filter.Type(x => x.TrackingToken, BsonType.String)
            }),
        // The secure-file sweep's query. The flag is stored only when set, so the sparse index holds only the cases that carry a secure
        // file and the hourly sweep reads those rather than every case.
        new(Builders<SupportCaseEntity>.IndexKeys.Ascending(
                $"{nameof(SupportCaseEntity.Messages)}.{nameof(SupportMessageEntity.Attachments)}.{nameof(SupportAttachmentEntity.Secure)}"),
            new CreateIndexOptions { Sparse = true, Name = "Messages_Attachments_Secure" })
    ];
}
