using System.Security.Claims;
using Microsoft.Extensions.Options;
using Tharga.Team.Email.Users;
using Tharga.Team.Service;
using Tharga.Team.Service.Audit;

namespace Tharga.Team.Email.Tests.Users;

/// <summary>
/// A mail marked sensitive (Tharga/Team#559): sent with its text, which is gone once the mail is done however it ends, kept while it waits to be tried again,
/// never shown to staff, and refused by an outbox that could not remove it.
/// </summary>
/// <remarks>The people and addresses are made up; the link stands for a one-time credential.</remarks>
public class UserMailSensitiveTests
{
    private const string First = "instance-a";
    private const string Secret = "https://app.example.com/open/one-time-token";
    private const string Stranger = "stranger-1";

    private readonly UserMailFixture _mail = new();

    private static UserMail Sensitive(bool sensitive = true) => new()
    {
        RecipientUserKey = UserMailFixture.UserKey,
        Category = UserMailFixture.News,
        Subject = "Your documents",
        BodyHtml = $"<p><a href=\"{Secret}\">Open your documents</a></p>",
        Attachments = [new UserMailAttachment { FileName = "terms.pdf", ContentType = "application/pdf", Content = [1, 2, 3] }],
        SensitiveBody = sensitive
    };

    private static void AssertNothingKept(UserMailItem item)
    {
        Assert.True(item.Mail.SensitiveBody);
        Assert.Null(item.Mail.Body);
        Assert.Null(item.Mail.BodyHtml);
        var file = item.Mail.Attachments.Single();
        Assert.Null(file.Content);
        Assert.Equal(("terms.pdf", 3L), (file.FileName, file.Size));
    }

    // ---- the purge

    [Fact]
    public async Task ASensitiveMail_IsSentWithItsText_AndOnceSentItsTextAndFilesAreGone()
    {
        await _mail.Queue.QueueAsync(Sensitive());

        Assert.Equal(UserMailStatus.Sent, await _mail.Dispatcher().SendNextAsync(First, default));

        var sent = Assert.Single(_mail.Mail.Sent);
        Assert.Contains(Secret, sent.BodyHtml);
        Assert.Contains(Secret, sent.Body);
        Assert.Equal([1, 2, 3], sent.Attachments.Single().Content);
        AssertNothingKept(_mail.Outbox.Single);
        Assert.Equal(("Your documents", UserMailStatus.Sent), (_mail.Outbox.Single.Mail.Subject, _mail.Outbox.Single.Status));
    }

    [Fact]
    public async Task ASensitiveMail_ThatIsSkipped_LosesItsText()
    {
        await _mail.Queue.QueueAsync(Sensitive());
        await _mail.Store.SetChoiceAsync(UserMailFixture.UserKey, UserMailFixture.News, false);

        Assert.Equal(UserMailStatus.Skipped, await _mail.Dispatcher().SendNextAsync(First, default));

        AssertNothingKept(_mail.Outbox.Single);
    }

    [Fact]
    public async Task ASensitiveMail_WaitingToBeTriedAgain_KeepsItsText_UntilItIsGivenUp()
    {
        var mail = new UserMailFixture(o => o.MaxAttempts = 2);
        mail.Mail.Respond = _ => MailSendResult.Failed("451 try later");
        await mail.Queue.QueueAsync(Sensitive());
        var dispatcher = mail.Dispatcher();

        Assert.Equal(UserMailStatus.Queued, await dispatcher.SendNextAsync(First, default));
        Assert.Contains(Secret, mail.Outbox.Single.Mail.BodyHtml);
        Assert.Equal([1, 2, 3], mail.Outbox.Single.Mail.Attachments.Single().Content);

        for (var i = 0; i < 2; i++)
        {
            mail.Time.Advance(TimeSpan.FromHours(1));
            await dispatcher.SendNextAsync(First, default);
        }

        Assert.Equal(UserMailStatus.Failed, mail.Outbox.Single.Status);
        AssertNothingKept(mail.Outbox.Single);
    }

    [Fact]
    public async Task ASensitiveMail_SentAtOnce_IsSent_AndItsTextIsGone()
    {
        var queue = new UserMailQueue(_mail.Categories, _mail.Outbox, _mail.Wrapped, _mail.Time, _mail.Dispatcher());

        var delivery = await queue.SendNowAsync(Sensitive());

        Assert.Equal(UserMailStatus.Sent, delivery.Status);
        Assert.True(delivery.SensitiveBody);
        Assert.Contains(Secret, Assert.Single(_mail.Mail.Sent).BodyHtml);
        AssertNothingKept(_mail.Outbox.Single);
    }

    [Fact]
    public async Task AMailThatIsNotSensitive_KeepsItsText_AsBefore()
    {
        await _mail.Queue.QueueAsync(Sensitive(sensitive: false));

        await _mail.Dispatcher().SendNextAsync(First, default);

        Assert.False(_mail.Outbox.Single.Mail.SensitiveBody);
        Assert.Contains(Secret, _mail.Outbox.Single.Mail.BodyHtml);
    }

    // ---- what reads say

    [Fact]
    public async Task TheQueue_SaysAMailWasSensitive_InTheDelivery_AndInTheRecipientsList()
    {
        var queued = await _mail.Queue.QueueAsync(Sensitive());

        Assert.True((await _mail.Queue.GetAsync(queued.Id, TestContext.Current.CancellationToken)).SensitiveBody);
        Assert.True(Assert.Single((await _mail.Queue.ListForRecipientAsync(UserMailFixture.UserKey, null, cancellationToken: TestContext.Current.CancellationToken)).Items).SensitiveBody);
    }

    /// <summary>Staff reading what a mail said get no text for a sensitive one, even while it waits and the outbox still holds it.</summary>
    [Fact]
    public async Task StaffReadingASensitiveMail_GetNoText_WhileItWaits_NorOnceSent()
    {
        var queued = await _mail.Queue.QueueAsync(Sensitive());

        var waiting = await ContentService(Stranger, Manage).GetMailContentAsync(queued.Id, TestContext.Current.CancellationToken);
        await _mail.Dispatcher().SendNextAsync(First, default);
        var sent = await ContentService(Stranger, Manage).GetMailContentAsync(queued.Id, TestContext.Current.CancellationToken);

        foreach (var content in new[] { waiting, sent })
        {
            Assert.True(content.Mail.SensitiveBody);
            Assert.Equal("Your documents", content.Mail.Subject);
            Assert.Null(content.Body);
            Assert.Null(content.BodyHtml);
        }
    }

    [Fact]
    public async Task TheMailLog_SaysAMailWasSensitive()
    {
        await _mail.Queue.QueueAsync(Sensitive());
        await _mail.Dispatcher().SendNextAsync(First, default);

        var page = await ContentService(Stranger, Manage).ListAllAsync(cancellationToken: TestContext.Current.CancellationToken);

        Assert.True(Assert.Single(page.Items).SensitiveBody);
    }

    // ---- an outbox that cannot remove it

    [Fact]
    public async Task AnOutboxThatCannotRemoveTheText_RefusesASensitiveMail_AndSaysWhy()
    {
        _mail.Outbox.PurgesSensitiveBody = false;

        var refusal = await Assert.ThrowsAsync<NotSupportedException>(() => _mail.Queue.QueueAsync(Sensitive()));

        Assert.Contains(nameof(IUserMailOutbox.PurgesSensitiveBody), refusal.Message);
        Assert.Contains(nameof(InMemoryUserMailOutbox), refusal.Message);
        Assert.Empty(_mail.Outbox.Items);
    }

    [Fact]
    public async Task AnOutboxThatCannotRemoveTheText_RefusesASensitiveMailSentAtOnce_AndSendsNothing()
    {
        _mail.Outbox.PurgesSensitiveBody = false;
        var queue = new UserMailQueue(_mail.Categories, _mail.Outbox, _mail.Wrapped, _mail.Time, _mail.Dispatcher());

        await Assert.ThrowsAsync<NotSupportedException>(() => queue.SendNowAsync(Sensitive()));

        Assert.Empty(_mail.Outbox.Items);
        Assert.Empty(_mail.Mail.Sent);
    }

    [Fact]
    public async Task AnOutboxThatCannotRemoveTheText_StillTakesMailThatIsNotSensitive()
    {
        _mail.Outbox.PurgesSensitiveBody = false;

        await _mail.Queue.QueueAsync(Sensitive(sensitive: false));

        Assert.Single(_mail.Outbox.Items);
    }

    private static Claim Manage => new(TeamClaimTypes.SystemScope, SystemUserScopes.Manage);

    private UserMailHistoryService ContentService(string currentUserKey, params Claim[] claims)
    {
        var users = Substitute.For<IUserService>();
        users.GetCurrentUserAsync(Arg.Any<ClaimsPrincipal>()).Returns(_ =>
        {
            var user = Substitute.For<IUser>();
            user.Key.Returns(currentUserKey);
            return Task.FromResult(user);
        });

        var principal = new ClaimsPrincipal(new ClaimsIdentity([new Claim(ClaimTypes.Name, "Sam"), .. claims], "Test"));

        return new UserMailHistoryService(_mail.Queue, _mail.Recipients, new TeamAuthorizer(new FixedPrincipal(principal)), users,
            new CompositeAuditLogger([_mail.Audit], Options.Create(new AuditOptions())), new AuditEntryFactory(null), _mail.Outbox);
    }

    private sealed class FixedPrincipal(ClaimsPrincipal principal) : ITeamPrincipalAccessor
    {
        public ValueTask<ClaimsPrincipal> GetCurrentAsync() => ValueTask.FromResult(principal);
    }
}
