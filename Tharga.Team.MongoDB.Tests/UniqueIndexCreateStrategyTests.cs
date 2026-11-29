using System.Collections;
using System.Reflection;
using System.Runtime.CompilerServices;
using MongoDB.Driver;
using Tharga.MongoDB.Configuration;

namespace Tharga.Team.MongoDB.Tests;

/// <summary>
/// Every Team collection that declares a unique index creates itself on first access (Tharga/Team#587). Tharga.MongoDB
/// assures the indexes of a collection that does not exist yet only on its first write, and lets concurrent writers past
/// before the index exists (Tharga/MongoDB#207), so a guard that relies on the index fails on a fresh database. With
/// <see cref="CreateStrategy.CreateOnGet"/> the collection and its indexes are created inside the fetch lock instead.
/// The collections in <c>Tharga.Team.Service</c> are checked by its own tests.
/// </summary>
public class UniqueIndexCreateStrategyTests
{
    public record TestMember : TeamMemberBase;
    public record TestTeam : TeamEntityBase<TestMember>;

    /// <summary>How each generic collection is closed for the scan. A new generic collection needs a line here.</summary>
    private static readonly Dictionary<Type, Type[]> _genericArguments = new()
    {
        [typeof(UserRepositoryCollection<>)] = [typeof(UserServiceRepositoryBaseRaceTests.TestUserEntity)],
        [typeof(TeamRepositoryCollection<,>)] = [typeof(TestTeam), typeof(TestMember)],
    };

    [Fact]
    public void EveryCollectionWithAUniqueIndex_IsCreatedOnFirstAccess()
    {
        var problems = new List<string>();

        foreach (var type in CollectionTypes())
        {
            var closed = Close(type, problems);
            if (closed == null) continue;

            var instance = RuntimeHelpers.GetUninitializedObject(closed);
            if (!DeclaresUniqueIndex(closed, instance, problems)) continue;

            var strategy = Strategy(closed, instance);
            if (strategy != CreateStrategy.CreateOnGet) problems.Add($"{closed.Name} declares a unique index but its {nameof(CreateStrategy)} is {strategy?.ToString() ?? "not overridden"}.");
        }

        Assert.True(problems.Count == 0, string.Join(Environment.NewLine, problems));
    }

    [Theory]
    [InlineData(typeof(UserRepositoryCollection<>))]
    [InlineData(typeof(TeamRepositoryCollection<,>))]
    [InlineData(typeof(UserSessionCollection))]
    public void TheScan_FindsTheCollectionsItGuards(Type expected)
    {
        Assert.Contains(expected, CollectionTypes());
    }

    [Fact]
    public void AHostSubclassOfTheUserCollection_InheritsIt()
    {
        var instance = (RegisterUserRepositoryTests.CustomCollection)RuntimeHelpers.GetUninitializedObject(typeof(RegisterUserRepositoryTests.CustomCollection));

        Assert.Equal(CreateStrategy.CreateOnGet, instance.CreateCollectionStrategy);
    }

    private static IEnumerable<Type> CollectionTypes()
        => typeof(UserRepositoryCollection<>).Assembly.GetTypes().Where(x => x.IsClass && !x.IsAbstract && IsDiskCollection(x));

    private static bool IsDiskCollection(Type type)
    {
        for (var current = type.BaseType; current != null; current = current.BaseType)
        {
            if (current.IsGenericType && current.GetGenericTypeDefinition().FullName?.StartsWith("Tharga.MongoDB.Disk.DiskRepositoryCollectionBase`") == true) return true;
        }

        return false;
    }

    private static Type Close(Type type, List<string> problems)
    {
        if (!type.IsGenericTypeDefinition) return type;
        if (_genericArguments.TryGetValue(type, out var arguments)) return type.MakeGenericType(arguments);

        problems.Add($"{type.Name} is generic: add how to close it to {nameof(_genericArguments)}.");
        return null;
    }

    private static bool DeclaresUniqueIndex(Type type, object instance, List<string> problems)
    {
        try
        {
            var indices = (IEnumerable)type.GetProperty("Indices", BindingFlags.Public | BindingFlags.Instance)!.GetValue(instance);
            return indices != null && indices.Cast<object>().Any(x => (x.GetType().GetProperty("Options")!.GetValue(x) as CreateIndexOptions)?.Unique == true);
        }
        catch (TargetInvocationException e)
        {
            problems.Add($"{type.Name}: its indices could not be read without its constructor ({e.InnerException?.Message}).");
            return false;
        }
    }

    private static CreateStrategy? Strategy(Type type, object instance)
    {
        try
        {
            return (CreateStrategy)type.GetProperty("CreateCollectionStrategy", BindingFlags.Public | BindingFlags.Instance)!.GetValue(instance)!;
        }
        catch (TargetInvocationException)
        {
            // The base reads the configured strategy from a service the uninitialized instance does not have.
            return null;
        }
    }
}
