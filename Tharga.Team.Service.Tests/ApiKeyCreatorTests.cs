using System.Text.Encodings.Web;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using MongoDB.Bson;
using MongoDB.Bson.Serialization;
using Tharga.Team.Service.Audit;
using Tharga.Toolkit.Password;

namespace Tharga.Team.Service.Tests;

/// <summary>
/// A team key records the member who created it, and a key call carries that member as <see cref="TeamClaimTypes.ApiKeyCreator"/>, so a host can name the
/// person behind a shared key (Tharga/Team#578).
/// </summary>
/// <remarks>
/// <b>The tests to keep are the ones for hosts.</b> A host's own key type and its own store were written before the creator existed, and must compile and
/// keep working unchanged: they simply record none.
/// </remarks>
public class ApiKeyCreatorTests
{
    private const string TeamKey = "acme";
    private const string CreatorKey = "user-1";
    private const string Secret = "the-secret";

    // --- the store ---

    private readonly IApiKeyRepository _repository = Substitute.For<IApiKeyRepository>();
    private readonly IApiKeyService _keyService = Substitute.For<IApiKeyService>();

    private ApiKeyAdministrationService Store()
    {
        _keyService.BuildApiKey(Arg.Any<string>(), Arg.Any<Func<string>>()).Returns("new-key");
        _keyService.Encrypt(Arg.Any<string>()).Returns("new-hash");
        _repository.AddAsync(Arg.Any<ApiKeyEntity>()).Returns(ci => Task.FromResult(ci.Arg<ApiKeyEntity>()));
        return new ApiKeyAdministrationService(_repository, _keyService);
    }

    [Fact]
    public async Task TheStore_KeepsTheCreator()
    {
        var created = await Store().CreateKeyAsync(TeamKey, "Integration", AccessLevel.User, null, null, null, null, "alice@example.com", null, CreatorKey);

        Assert.Equal(CreatorKey, created.CreatedByMemberKey);
        await _repository.Received(1).AddAsync(Arg.Is<ApiKeyEntity>(e => e.CreatedByMemberKey == CreatorKey && e.OwnerMemberKey == null));
    }

    [Fact]
    public async Task TheOlderOverload_RecordsNoCreator()
    {
        var created = await Store().CreateKeyAsync(TeamKey, "Integration", AccessLevel.User, createdBy: "alice@example.com");

        Assert.Null(created.CreatedByMemberKey);
    }

    [Fact]
    public async Task ARefreshedKey_KeepsItsCreator()
    {
        var store = Store();
        var existing = new ApiKeyEntity { Id = ObjectId.GenerateNewId(), Key = "key-1", Name = "Integration", ApiKeyHash = "old-hash", TeamKey = TeamKey, CreatedByMemberKey = CreatorKey };
        _repository.GetAsync("key-1").Returns(Task.FromResult(existing));

        var refreshed = await store.RefreshKeyAsync(TeamKey, "key-1");

        Assert.Equal(CreatorKey, refreshed.CreatedByMemberKey);
        await _repository.Received(1).UpdateAsync("key-1", Arg.Is<ApiKeyEntity>(e => e.CreatedByMemberKey == CreatorKey));
    }

    [Fact]
    public void TheCreator_RoundTripsThroughBson()
    {
        var entity = new ApiKeyEntity { Id = ObjectId.GenerateNewId(), Key = "key-1", Name = "Integration", ApiKeyHash = "hash", TeamKey = TeamKey, CreatedByMemberKey = CreatorKey };

        var back = BsonSerializer.Deserialize<ApiKeyEntity>(entity.ToBson());

        Assert.Equal(CreatorKey, back.CreatedByMemberKey);
    }

    [Fact]
    public void AKeyWithNoCreator_IsStoredWithoutTheField_AndAnOlderDocumentReadsAsNone()
    {
        var entity = new ApiKeyEntity { Id = ObjectId.GenerateNewId(), Key = "key-1", Name = "Integration", ApiKeyHash = "hash", TeamKey = TeamKey };

        var document = entity.ToBsonDocument();
        var back = BsonSerializer.Deserialize<ApiKeyEntity>(document);

        Assert.False(document.Contains(nameof(ApiKeyEntity.CreatedByMemberKey)));
        Assert.Null(back.CreatedByMemberKey);
    }

    // --- a host's own store, and the decorators ---

    [Fact]
    public async Task AStoreWrittenBeforeTheCreator_IsCalledThroughTheOverloadItHas()
    {
        var store = new OlderStore();
        IApiKeyAdministrationService contract = store;

        var created = await contract.CreateKeyAsync(TeamKey, "Integration", AccessLevel.User, null, null, null, null, "alice@example.com", null, CreatorKey);

        Assert.Same(store.Created, created);
        Assert.Equal(("Integration", "alice@example.com"), store.Calls.Single());
    }

    [Fact]
    public async Task AStoreWrittenBeforeTheCreator_StillCreatesKeys_ThroughTheManagementService()
    {
        var store = new OlderStore();

        var created = await new ApiKeyManagementService(store).CreateKeyAsync(TeamKey, "Integration", AccessLevel.User);

        Assert.Same(store.Created, created);
        Assert.Single(store.Calls);
    }

    [Fact]
    public async Task TheLifecycleDecorator_ForwardsTheCreator()
    {
        var inner = Substitute.For<IApiKeyAdministrationService>();

        await new ApiKeyLifecycleDecorator(inner, []).CreateKeyAsync(TeamKey, "Integration", AccessLevel.User, null, null, null, null, "alice", null, CreatorKey);

        await inner.Received(1).CreateKeyAsync(TeamKey, "Integration", AccessLevel.User, null, null, null, null, "alice", null, CreatorKey);
    }

    [Fact]
    public async Task TheAuditDecorator_ForwardsTheCreator()
    {
        var inner = Substitute.For<IApiKeyAdministrationService>();
        var (logger, _) = FakeAuditLoggerFactory.Create();

        await new AuditingApiKeyServiceDecorator(inner, logger, Substitute.For<IHttpContextAccessor>())
            .CreateKeyAsync(TeamKey, "Integration", AccessLevel.User, null, null, null, null, "alice", null, CreatorKey);

        await inner.Received(1).CreateKeyAsync(TeamKey, "Integration", AccessLevel.User, null, null, null, null, "alice", null, CreatorKey);
    }

    // --- the claim ---

    private readonly IApiKeyAdministrationService _apiKeys = Substitute.For<IApiKeyAdministrationService>();
    private readonly ITeamService _teamService = Substitute.For<ITeamService>();
    private readonly IUserService _userService = Substitute.For<IUserService>();

    private IApiKey TeamKeyCreatedBy(string creator, string owner = null)
    {
        var team = Substitute.For<ITeam>();
        team.Key.Returns(TeamKey);
        _teamService.GetTeamByKeyAsync(TeamKey).Returns(team);

        var key = Substitute.For<IApiKey>();
        key.Key.Returns("key-id");
        key.TeamKey.Returns(TeamKey);
        key.Name.Returns("Integration");
        key.Tags.Returns(Array.Empty<Tag>());
        key.AccessLevel.Returns(AccessLevel.User);
        key.OwnerMemberKey.Returns(owner);
        key.CreatedByMemberKey.Returns(creator);
        _apiKeys.GetByApiKeyAsync(Secret).Returns(key);

        if (owner != null)
        {
            _teamService.GetTeamMemberAsync(TeamKey, owner).Returns(new Member());
            _userService.GetUserByKeyAsync(owner).Returns(new User());
        }

        return key;
    }

    private async Task<AuthenticateResult> Authenticate()
    {
        var context = new DefaultHttpContext();
        context.Request.Headers[ApiKeyConstants.HeaderName] = Secret;

        var optionsMonitor = Substitute.For<IOptionsMonitor<AuthenticationSchemeOptions>>();
        optionsMonitor.Get(ApiKeyConstants.SchemeName).Returns(new AuthenticationSchemeOptions());
        var loggerFactory = Substitute.For<ILoggerFactory>();
        loggerFactory.CreateLogger(Arg.Any<string>()).Returns(Substitute.For<ILogger>());

        var handler = new ApiKeyAuthenticationHandler(optionsMonitor, loggerFactory, UrlEncoder.Default, _apiKeys,
            new ScopeRegistry(), teamService: _teamService, userService: _userService);
        await handler.InitializeAsync(new AuthenticationScheme(ApiKeyConstants.SchemeName, "API Key", typeof(ApiKeyAuthenticationHandler)), context);
        return await handler.AuthenticateAsync();
    }

    [Fact]
    public async Task ASharedKey_CarriesItsCreator()
    {
        TeamKeyCreatedBy(CreatorKey);

        var result = await Authenticate();

        Assert.True(result.Succeeded);
        Assert.Equal(CreatorKey, result.Principal.FindFirst(TeamClaimTypes.ApiKeyCreator)?.Value);
        Assert.Null(result.Principal.FindFirst(TeamClaimTypes.ApiKeyOwner));
    }

    /// <summary>Who created the key, not who stands behind it now: the key keeps working after they leave, and nobody is looked up to say so.</summary>
    [Fact]
    public async Task ASharedKey_KeepsItsCreator_AfterTheCreatorLeftTheTeam()
    {
        TeamKeyCreatedBy(CreatorKey);
        _teamService.GetTeamMemberAsync(TeamKey, CreatorKey).Returns((ITeamMember)null);

        var result = await Authenticate();

        Assert.True(result.Succeeded);
        Assert.Equal(CreatorKey, result.Principal.FindFirst(TeamClaimTypes.ApiKeyCreator)?.Value);
        await _teamService.DidNotReceive().GetTeamMemberAsync(Arg.Any<string>(), Arg.Any<string>());
    }

    [Fact]
    public async Task APersonalKey_CarriesItsCreator_AsWellAsItsOwner()
    {
        TeamKeyCreatedBy(CreatorKey, owner: CreatorKey);

        var result = await Authenticate();

        Assert.True(result.Succeeded);
        Assert.Equal(CreatorKey, result.Principal.FindFirst(TeamClaimTypes.ApiKeyCreator)?.Value);
        Assert.Equal(CreatorKey, result.Principal.FindFirst(TeamClaimTypes.ApiKeyOwner)?.Value);
    }

    [Fact]
    public async Task AKeyNoMemberCreated_CarriesNoCreator()
    {
        TeamKeyCreatedBy(creator: null);

        var result = await Authenticate();

        Assert.True(result.Succeeded);
        Assert.Null(result.Principal.FindFirst(TeamClaimTypes.ApiKeyCreator));
    }

    /// <summary>The claim names a person and grants nothing: the key is not its creator's session.</summary>
    [Fact]
    public async Task TheCreator_IsNotTheCallersMemberKey()
    {
        TeamKeyCreatedBy(CreatorKey);

        var result = await Authenticate();

        Assert.Null(result.Principal.FindFirst(TeamClaimTypes.MemberKey));
    }

    [Fact]
    public async Task AHostsOwnKeyType_WrittenBeforeTheCreator_CarriesNone()
    {
        var team = Substitute.For<ITeam>();
        team.Key.Returns(TeamKey);
        _teamService.GetTeamByKeyAsync(TeamKey).Returns(team);
        _apiKeys.GetByApiKeyAsync(Secret).Returns(new HostKey());

        var result = await Authenticate();

        Assert.True(result.Succeeded);
        Assert.Null(result.Principal.FindFirst(TeamClaimTypes.ApiKeyCreator));
    }

    // --- doubles ---

    private sealed record Member : ITeamMember
    {
        public string Key { get; init; } = CreatorKey;
        public string Name { get; init; }
        public Invitation Invitation { get; init; }
        public DateTime? LastSeen { get; init; }
        public MembershipState? State { get; init; } = MembershipState.Member;
        public AccessLevel? AccessLevel { get; init; } = Tharga.Team.AccessLevel.User;
        public string[] TenantRoles { get; init; } = [];
        public string[] ScopeOverrides { get; init; } = [];
        public DateTime? SuspendedAt { get; init; }
    }

    private sealed record User : IUser
    {
        public string Key { get; init; } = CreatorKey;
        public string Identity { get; init; } = "sub-of-creator";
        public string Name { get; init; }
        public string EMail { get; init; }
        public DateTime? DisabledAt { get; init; }
    }

    /// <summary>A host's own key type, as written before the creator existed.</summary>
    private sealed record HostKey : IApiKey
    {
        public string Key { get; init; } = "host-key";
        public string Name { get; init; } = "Host key";
        public string ApiKey { get; init; }
        public string TeamKey { get; init; } = ApiKeyCreatorTests.TeamKey;
        public string[] SystemScopes { get; init; }
        public string CreatedBy { get; init; } = "alice@example.com";
        public string OwnerMemberKey { get; init; }
        public IReadOnlyList<Tag> Tags { get; init; } = [];
        public AccessLevel? AccessLevel { get; init; } = Tharga.Team.AccessLevel.User;
        public string[] Roles { get; init; }
        public string[] ScopeOverrides { get; init; }
        public DateTime? ExpiryDate { get; init; }
        public DateTime? CreatedAt { get; init; }
        public DateTime? LastUsedAt { get; init; }
        public DateTime? DisabledAt { get; init; }
        public string DisabledBy { get; init; }
    }

    /// <summary>A host's own store, as written before the creator existed: it has only the older overload.</summary>
    private sealed class OlderStore : IApiKeyAdministrationService
    {
        public IApiKey Created { get; } = new HostKey();
        public List<(string Name, string CreatedBy)> Calls { get; } = [];

        public Task<IApiKey> CreateKeyAsync(string teamKey, string name, AccessLevel accessLevel, string[] roles = null, string[] scopeOverrides = null, DateTime? expiryDate = null, IReadOnlyList<Tag> tags = null, string createdBy = null, string ownerMemberKey = null)
        {
            Calls.Add((name, createdBy));
            return Task.FromResult(Created);
        }

        public Task<IApiKey> GetByApiKeyAsync(string apiKey) => throw new NotSupportedException();
        public IAsyncEnumerable<IApiKey> GetKeysAsync(string teamKey) => throw new NotSupportedException();
        public Task<IApiKey> RefreshKeyAsync(string teamKey, string key) => throw new NotSupportedException();
        public Task LockKeyAsync(string teamKey, string key) => throw new NotSupportedException();
        public Task SetKeyDisabledAsync(string teamKey, string key, bool disabled, string actor = null) => throw new NotSupportedException();
        public Task DeleteKeyAsync(string teamKey, string key) => throw new NotSupportedException();
        public Task SetScopeOverridesAsync(string teamKey, string key, string[] scopes) => throw new NotSupportedException();
        public Task SetRolesAsync(string teamKey, string key, string[] roles) => throw new NotSupportedException();
        public IAsyncEnumerable<IApiKey> GetSystemKeysAsync() => throw new NotSupportedException();
        public Task<IApiKey> CreateSystemKeyAsync(string name, string[] scopes, DateTime? expiryDate = null, string createdBy = null) => throw new NotSupportedException();
        public Task<IApiKey> RefreshSystemKeyAsync(string key) => throw new NotSupportedException();
        public Task LockSystemKeyAsync(string key) => throw new NotSupportedException();
        public Task SetSystemKeyDisabledAsync(string key, bool disabled, string actor = null) => throw new NotSupportedException();
        public Task DeleteSystemKeyAsync(string key) => throw new NotSupportedException();
    }
}
