using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using MongoDB.Driver;
using Tharga.MongoDB;
using User = Tharga.Team.MongoDB.Tests.UserServiceRepositoryBaseRaceTests.TestUserEntity;

namespace Tharga.Team.MongoDB.Tests;

/// <summary>
/// The user collection is opened at startup, which creates it and its unique <c>Identity</c> index on a fresh database, and a
/// failed index on it is reported as an error (Tharga/Team#587). The check never stops the host.
/// </summary>
public class UserCollectionCheckTests
{
    private readonly CapturingLogger _logger = new();

    [Fact]
    public void AUserRepository_RegistersTheCheck_AsASingletonThatOpensItsOwnScope()
    {
        var services = new ServiceCollection();
        services.AddThargaTeamRepository(o => o.RegisterUserRepository<User>());

        var descriptor = Assert.Single(services, s => s.ServiceType == typeof(IHostedService) && s.ImplementationType == typeof(UserCollectionCheck<User>));
        Assert.Equal(ServiceLifetime.Singleton, descriptor.Lifetime);
        Assert.Contains(typeof(UserCollectionCheck<User>).GetConstructors().Single().GetParameters(), p => p.ParameterType == typeof(IServiceScopeFactory));
    }

    [Fact]
    public void WithoutAUserRepository_NothingIsRegistered()
    {
        var services = new ServiceCollection();
        services.AddThargaTeamRepository(o => o.RegisterTeamRepository<SupportCollectionWarmUpTests.TestTeamEntity, SupportCollectionWarmUpTests.TestMember>());

        Assert.DoesNotContain(services, s => s.ImplementationType is { IsGenericType: true } type && type.GetGenericTypeDefinition() == typeof(UserCollectionCheck<>));
    }

    [Fact]
    public async Task TheCollectionIsOpened_AndNothingIsReported_WhenItsIndexesAreInPlace()
    {
        var collection = Collection();

        await Check(collection).CheckAsync(CancellationToken.None);

        await collection.Received(1).GetOneAsync(Arg.Any<FilterDefinition<User>>(), Arg.Any<OneOption<User>>(), Arg.Any<CancellationToken>());
        Assert.DoesNotContain(_logger.Entries, x => x.Level >= LogLevel.Warning);
    }

    [Fact]
    public async Task TheCollectionIsOpened_WithFirstOrDefault_SoDuplicatesCannotMakeTheCheckThrow()
    {
        var collection = Collection();

        await Check(collection).CheckAsync(CancellationToken.None);

        await collection.Received(1).GetOneAsync(Arg.Any<FilterDefinition<User>>(), OneOption<User>.FirstOrDefault, Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task AFailedIdentityIndex_IsAnError_ThatSaysWhatToDo()
    {
        var collection = Collection(new IndexFailure { Operation = IndexFailOperation.Create, Name = "Identity", LastErrorMessage = "E11000 duplicate key error" });

        await Check(collection).CheckAsync(CancellationToken.None);

        var entry = Assert.Single(_logger.Entries, x => x.Level == LogLevel.Error);
        Assert.Contains("unique Identity index", entry.Message);
        Assert.Contains("E11000 duplicate key error", entry.Message);
        Assert.Contains("Remove the extra rows", entry.Message);
    }

    [Fact]
    public async Task AnotherFailedIndex_IsAnError_ThatNamesIt()
    {
        var collection = Collection(new IndexFailure { Operation = IndexFailOperation.Create, Name = "Tenant_EMail", LastErrorMessage = "bad key" });

        await Check(collection).CheckAsync(CancellationToken.None);

        var entry = Assert.Single(_logger.Entries, x => x.Level == LogLevel.Error);
        Assert.Contains("Tenant_EMail", entry.Message);
        Assert.Contains("bad key", entry.Message);
    }

    [Fact]
    public async Task AnUnreachableDatabase_IsLoggedAtDebug_AndDoesNotThrow()
    {
        var collection = Collection();
        collection.GetOneAsync(Arg.Any<FilterDefinition<User>>(), Arg.Any<OneOption<User>>(), Arg.Any<CancellationToken>())
            .Returns<Task<User>>(_ => throw new TimeoutException("No server answered."));

        await Check(collection).CheckAsync(CancellationToken.None);

        var entry = Assert.Single(_logger.Entries);
        Assert.Equal(LogLevel.Debug, entry.Level);
    }

    [Fact]
    public async Task WithNoUserCollection_ItDoesNothing()
    {
        var sut = new UserCollectionCheck<User>(new ServiceCollection().BuildServiceProvider().GetRequiredService<IServiceScopeFactory>(), _logger);

        await sut.CheckAsync(CancellationToken.None);

        Assert.Empty(_logger.Entries);
    }

    [Fact]
    public async Task StartAsync_ReturnsAtOnce_AndDoesNotWaitForTheDatabase()
    {
        var gate = new TaskCompletionSource<User>();
        var collection = Collection();
        collection.GetOneAsync(Arg.Any<FilterDefinition<User>>(), Arg.Any<OneOption<User>>(), Arg.Any<CancellationToken>()).Returns(gate.Task);

        var start = Check(collection).StartAsync(CancellationToken.None);

        Assert.True(start.IsCompleted);
        gate.SetResult(null);
        await start;
    }

    private UserCollectionCheck<User> Check(IUserRepositoryCollection<User> collection)
    {
        var services = new ServiceCollection();
        services.AddTransient(_ => collection);
        return new UserCollectionCheck<User>(services.BuildServiceProvider().GetRequiredService<IServiceScopeFactory>(), _logger);
    }

    private static IUserRepositoryCollection<User> Collection(params IndexFailure[] failures)
    {
        var collection = Substitute.For<IUserRepositoryCollection<User>>();
        collection.GetOneAsync(Arg.Any<FilterDefinition<User>>(), Arg.Any<OneOption<User>>(), Arg.Any<CancellationToken>()).Returns((User)null);
        collection.GetFailedIndices().Returns(failures);
        return collection;
    }

    private sealed class CapturingLogger : ILogger<UserCollectionCheck<User>>
    {
        private readonly object _lock = new();

        public List<(LogLevel Level, string Message)> Entries { get; } = [];

        public IDisposable BeginScope<TState>(TState state) where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception exception, Func<TState, Exception, string> formatter)
        {
            lock (_lock) Entries.Add((logLevel, formatter(state, exception)));
        }
    }
}
