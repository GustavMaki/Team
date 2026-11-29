using System.Linq.Expressions;
using System.Security.Claims;
using Microsoft.AspNetCore.Components.Authorization;
using Microsoft.Extensions.Logging;
using MongoDB.Bson;
using Tharga.MongoDB;
using User = Tharga.Team.MongoDB.Tests.UserServiceRepositoryBaseRaceTests.TestUserEntity;

namespace Tharga.Team.MongoDB.Tests;

/// <summary>
/// Duplicate <c>Identity</c> rows, which a fresh database could leave behind before its unique index existed (Tharga/Team#587),
/// give one answer, the same every time, instead of failing every page for that person, and are reported once.
/// </summary>
public class UserRepositoryDuplicateIdentityTests
{
    private readonly CapturingLogger _logger = new();

    [Fact]
    public async Task NoRow_GivesNull()
    {
        var sut = Repository(Collection());

        Assert.Null(await sut.GetAsync(NewIdentity()));
        Assert.Empty(_logger.Entries);
    }

    [Fact]
    public async Task OneRow_GivesIt_AndLogsNothing()
    {
        var identity = NewIdentity();
        var user = Row(identity, "u-only", minutesAgo: 5);

        var result = await Repository(Collection(user)).GetAsync(identity);

        Assert.Same(user, result);
        Assert.Empty(_logger.Entries);
    }

    [Fact]
    public async Task OnlyTheIdentityAskedFor_IsCounted()
    {
        var identity = NewIdentity();
        var user = Row(identity, "u-mine", minutesAgo: 5);

        var result = await Repository(Collection(Row(NewIdentity(), "u-other", minutesAgo: 9), user)).GetAsync(identity);

        Assert.Same(user, result);
        Assert.Empty(_logger.Entries);
    }

    [Fact]
    public async Task SeveralRows_GiveTheOldest_AndLogAnError()
    {
        var identity = NewIdentity();
        var newest = Row(identity, "u-newest", minutesAgo: 1);
        var oldest = Row(identity, "u-oldest", minutesAgo: 30);
        var middle = Row(identity, "u-middle", minutesAgo: 10);

        var result = await Repository(Collection(newest, oldest, middle)).GetAsync(identity);

        Assert.Same(oldest, result);
        var entry = Assert.Single(_logger.Entries);
        Assert.Equal(LogLevel.Error, entry.Level);
        Assert.Contains(identity, entry.Message);
        Assert.Contains("u-oldest", entry.Message);
        Assert.Contains("3 users", entry.Message);
        Assert.Contains("unique Identity index cannot be created", entry.Message);
    }

    [Fact]
    public async Task TheAnswer_IsTheSameEveryTime_WhateverOrderTheRowsComeIn()
    {
        var identity = NewIdentity();
        var older = Row(identity, "u-older", minutesAgo: 20);
        var newer = Row(identity, "u-newer", minutesAgo: 2);

        var first = await Repository(Collection(newer, older)).GetAsync(identity);
        var second = await Repository(Collection(older, newer)).GetAsync(identity);

        Assert.Equal("u-older", first.Key);
        Assert.Equal("u-older", second.Key);
    }

    [Fact]
    public async Task TheError_IsLoggedOnce_NotOnEveryPage()
    {
        var identity = NewIdentity();
        var rows = new[] { Row(identity, "u-a", minutesAgo: 8), Row(identity, "u-b", minutesAgo: 4) };

        // A repository per page, as the registration is transient.
        for (var page = 0; page < 3; page++) await Repository(Collection(rows)).GetAsync(identity);

        Assert.Single(_logger.Entries);
    }

    [Fact]
    public async Task ASignIn_WithDuplicates_UsesTheOldest_AndAddsNoOther()
    {
        var identity = NewIdentity();
        var collection = Collection(Row(identity, "u-later", minutesAgo: 3), Row(identity, "u-first", minutesAgo: 40));
        var service = new UserService(Repository(collection));

        var user = await service.InvokeGetUserAsync(new ClaimsPrincipal(new ClaimsIdentity([new Claim(ClaimTypes.NameIdentifier, identity)], "test")));

        Assert.Equal("u-first", user.Key);
        await collection.DidNotReceiveWithAnyArgs().TryAddAsync(default);
    }

    private UserRepository<User> Repository(IUserRepositoryCollection<User> collection) => new(collection, _logger);

    private static IUserRepositoryCollection<User> Collection(params User[] rows)
    {
        var collection = Substitute.For<IUserRepositoryCollection<User>>();
        collection.GetAsync(Arg.Any<Expression<Func<User, bool>>>(), Arg.Any<Options<User>>(), Arg.Any<CancellationToken>())
            .Returns(call => Stream(rows.Where(call.Arg<Expression<Func<User, bool>>>().Compile())));
        return collection;
    }

    private static async IAsyncEnumerable<User> Stream(IEnumerable<User> rows)
    {
        foreach (var row in rows) yield return row;
        await Task.CompletedTask;
    }

    // Each test has its own identity: the once-per-process report is shared by every repository of the entity type.
    private static string NewIdentity() => $"identity-{Guid.NewGuid():N}";

    private static User Row(string identity, string key, int minutesAgo)
        => new() { Id = ObjectId.GenerateNewId(DateTime.UtcNow.AddMinutes(-minutesAgo)), Identity = identity, Key = key };

    private sealed class UserService(IUserRepository<User> repository) : UserServiceRepositoryBase<User>(Substitute.For<AuthenticationStateProvider>(), repository)
    {
        protected override Task<User> CreateUserEntityAsync(ClaimsPrincipal claimsPrincipal, string identity) => throw new InvalidOperationException("A user exists, so none is created.");

        public Task<IUser> InvokeGetUserAsync(ClaimsPrincipal principal) => GetUserAsync(principal);
    }

    private sealed class CapturingLogger : ILogger<UserRepository<User>>
    {
        public List<(LogLevel Level, string Message)> Entries { get; } = [];

        public IDisposable BeginScope<TState>(TState state) where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception exception, Func<TState, Exception, string> formatter)
            => Entries.Add((logLevel, formatter(state, exception)));
    }
}
