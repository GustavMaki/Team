using System.Reflection;
using MongoDB.Bson;
using MongoDB.Bson.Serialization;
using MongoDB.Driver;
using Tharga.MongoDB;

namespace Tharga.Team.MongoDB.Tests;

/// <summary>
/// A sensitive mail in the MongoDB outbox (Tharga/Team#559): its text is stored apart from the bodies, every write that makes the mail done removes it in that
/// same write, nothing but a claim reads it back, and a mail stored done never stores it.
/// </summary>
/// <remarks>The people and addresses are made up; the link stands for a one-time credential.</remarks>
public class UserMailSensitiveStoreTests
{
    private static readonly DateTime Now = new(2026, 12, 1, 12, 0, 0, DateTimeKind.Utc);
    private const string Secret = "https://example.com/open/one-time-token";

    private readonly IUserMailCollection _mail = Substitute.For<IUserMailCollection>();
    private readonly IUserMailBatchCollection _batches = Substitute.For<IUserMailBatchCollection>();

    private UpdateDefinition<UserMailEntity> _update;

    private MongoUserMailOutbox Outbox => new(_mail, _batches);

    private static string Render(UpdateDefinition<UserMailEntity> update)
        => update.Render(new RenderArgs<UserMailEntity>(BsonSerializer.LookupSerializer<UserMailEntity>(), BsonSerializer.SerializerRegistry)).ToString();

    private static string Render(ProjectionDefinition<UserMailEntity> projection)
        => projection.Render(new RenderArgs<UserMailEntity>(BsonSerializer.LookupSerializer<UserMailEntity>(), BsonSerializer.SerializerRegistry)).ToString();

    private static EntityChangeResult<T> Changed<T>(T before)
        => (EntityChangeResult<T>)Activator.CreateInstance(typeof(EntityChangeResult<T>), BindingFlags.NonPublic | BindingFlags.Instance, null, [before, before], null);

    private void CaptureUpdate(UserMailEntity before)
    {
        _mail.UpdateOneAsync(Arg.Any<FilterDefinition<UserMailEntity>>(), Arg.Do<UpdateDefinition<UserMailEntity>>(x => _update = x), Arg.Any<OneOption<UserMailEntity>>(), Arg.Any<IClientSessionHandle>())
            .Returns(before == null ? null : Changed(before));
    }

    private static UserMail Mail(bool sensitive = true) => new()
    {
        RecipientUserKey = "user-1",
        Category = "documents",
        Subject = "Your documents",
        BodyHtml = $"<p><a href=\"{Secret}\">Open</a></p>",
        Body = $"Open: {Secret}",
        Attachments = [new UserMailAttachment { FileName = "terms.pdf", ContentType = "application/pdf", Content = [1, 2, 3], Size = 3 }],
        SensitiveBody = sensitive
    };

    [Fact]
    public void TheOutbox_DeclaresItRemovesSensitiveText()
    {
        Assert.True(((IUserMailOutbox)Outbox).PurgesSensitiveBody);
    }

    [Fact]
    public void ASensitiveMail_IsStoredWithItsTextApart_NeverInTheBodies()
    {
        var document = MongoUserMailOutbox.ToEntity(Mail(), Now).ToBsonDocument();

        Assert.Equal(BsonNull.Value, document["Body"]);
        Assert.False(document.Contains("BodyHtml"));
        Assert.True(document["SensitiveBody"].AsBoolean);
        Assert.Equal($"Open: {Secret}", document["SensitiveContent"]["Body"].AsString);
        Assert.Contains(Secret, document["SensitiveContent"]["BodyHtml"].AsString);
    }

    [Fact]
    public void AMailThatIsNotSensitive_IsStoredAsBefore()
    {
        var document = MongoUserMailOutbox.ToEntity(Mail(sensitive: false), Now).ToBsonDocument();

        Assert.Equal($"Open: {Secret}", document["Body"].AsString);
        Assert.False(document.Contains("SensitiveBody"));
        Assert.False(document.Contains("SensitiveContent"));
    }

    public static TheoryData<string> Outcomes => ["sent", "skipped", "failed"];

    /// <summary>The purge is part of the write that records the outcome: one find-and-modify, nothing left to sweep, and unconditional, so it costs nothing for other mail.</summary>
    [Theory]
    [MemberData(nameof(Outcomes))]
    public async Task EveryOutcome_RemovesTheSensitiveText_AndTheFilesBytes_InTheSameWrite(string outcome)
    {
        var stored = MongoUserMailOutbox.ToEntity(Mail(), Now);
        CaptureUpdate(stored);
        var id = stored.Id.ToString();

        var written = outcome switch
        {
            "sent" => await Outbox.MarkSentAsync(id, "instance-a", "<m1@example.com>", "anna@example.org", new UserMailRoute("app@example.com", null), Now),
            "skipped" => await Outbox.MarkSkippedAsync(id, "instance-a", "opted out", Now),
            _ => await Outbox.MarkFailedAsync(id, "instance-a", "550 no such user", Now)
        };

        Assert.True(written);
        var update = Render(_update);
        Assert.Contains("\"SensitiveContent\" : 1", update);
        Assert.Contains("\"Attachments.$[].Content\" : 1", update);
    }

    [Fact]
    public async Task AMailWaitingToBeTriedAgain_KeepsItsSensitiveText()
    {
        var stored = MongoUserMailOutbox.ToEntity(Mail(), Now);
        CaptureUpdate(stored);

        await Outbox.PostponeAsync(stored.Id.ToString(), "instance-a", "451 try later", Now.AddMinutes(2));

        Assert.DoesNotContain("SensitiveContent", Render(_update));
    }

    [Fact]
    public async Task SettingAnOutcome_RemovesTheSensitiveText()
    {
        var stored = MongoUserMailOutbox.ToEntity(Mail(), Now);
        CaptureUpdate(stored);

        await Outbox.SetOutcomeAsync(stored.Id.ToString(), UserMailStatus.Sent, null, "<m2@example.com>", null, Now);

        Assert.Contains("\"SensitiveContent\" : 1", Render(_update));
    }

    [Fact]
    public async Task AClaim_ReadsTheSensitiveTextBack_ToSendIt()
    {
        CaptureUpdate(MongoUserMailOutbox.ToEntity(Mail(), Now.AddMinutes(-1)));

        var claimed = await Outbox.ClaimNextAsync("instance-a", Now, TimeSpan.FromMinutes(5));

        Assert.True(claimed.Mail.SensitiveBody);
        Assert.Equal($"Open: {Secret}", claimed.Mail.Body);
        Assert.Contains(Secret, claimed.Mail.BodyHtml);
        Assert.Equal([1, 2, 3], claimed.Mail.Attachments.Single().Content);
    }

    [Fact]
    public async Task AMailSentAtOnce_IsHandedToItsSenderWithItsText_AndStoredWithItApart()
    {
        UserMailEntity added = null;
        await _mail.AddAsync(Arg.Do<UserMailEntity>(x => added = x), Arg.Any<IClientSessionHandle>());

        var item = await Outbox.AddClaimedAsync(Mail(), Now, "instance-a", TimeSpan.FromMinutes(5));

        Assert.Equal($"Open: {Secret}", item.Mail.Body);
        Assert.Null(added.Body);
        Assert.Equal($"Open: {Secret}", added.SensitiveContent.Body);
    }

    [Fact]
    public void AnyOtherRead_ReturnsNoSensitiveText_NorTheFilesBytes_ButSaysItWasSensitive()
    {
        var read = MongoUserMailOutbox.ToItem(MongoUserMailOutbox.ToEntity(Mail(), Now));

        Assert.True(read.Mail.SensitiveBody);
        Assert.Null(read.Mail.Body);
        Assert.Null(read.Mail.BodyHtml);
        var file = read.Mail.Attachments.Single();
        Assert.Null(file.Content);
        Assert.Equal(("terms.pdf", 3L), (file.FileName, file.Size));
    }

    [Fact]
    public async Task APageOfTheRecipientsHistory_LeavesOutTheSensitiveText()
    {
        Options<UserMailEntity> options = null;
        _mail.GetManyAsync(Arg.Any<FilterDefinition<UserMailEntity>>(), Arg.Do<Options<UserMailEntity>>(x => options = x), Arg.Any<CancellationToken>())
            .Returns(new Result<UserMailEntity, ObjectId> { Items = [] });

        await Outbox.ListForRecipientAsync("user-1", null, null, 20, TestContext.Current.CancellationToken);

        Assert.Contains("SensitiveContent", BsonDocument.Parse(Render(options.Projection)).Names);
    }

    [Fact]
    public async Task AMailStoredDone_StoresNoSensitiveText_NorTheFilesBytes()
    {
        UserMailEntity added = null;
        await _mail.AddAsync(Arg.Do<UserMailEntity>(x => added = x), Arg.Any<IClientSessionHandle>());

        await Outbox.AddCompletedAsync(Mail(), UserMailStatus.Sent, null, "<m3@example.com>", "anna@example.org", null, Now);

        Assert.True(added.SensitiveBody);
        Assert.Null(added.SensitiveContent);
        Assert.Null(added.Body);
        Assert.Null(added.BodyHtml);
        Assert.Null(added.Attachments.Single().Content);
        Assert.DoesNotContain(Secret, added.ToBsonDocument().ToString());
    }
}
