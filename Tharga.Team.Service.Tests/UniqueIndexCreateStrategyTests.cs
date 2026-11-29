using System.Collections;
using System.Reflection;
using System.Runtime.CompilerServices;
using MongoDB.Driver;
using Tharga.MongoDB.Configuration;

namespace Tharga.Team.Service.Tests;

/// <summary>
/// Every collection in <c>Tharga.Team.Service</c> that declares a unique index creates itself on first access (Tharga/Team#587),
/// so the index exists before anything writes to it. The same rule for <c>Tharga.Team.MongoDB</c> is checked by its own tests.
/// </summary>
public class UniqueIndexCreateStrategyTests
{
    [Fact]
    public void EveryCollectionWithAUniqueIndex_IsCreatedOnFirstAccess()
    {
        var problems = new List<string>();

        foreach (var type in CollectionTypes())
        {
            if (type.IsGenericTypeDefinition)
            {
                problems.Add($"{type.Name} is generic: close it here to check it.");
                continue;
            }

            var instance = RuntimeHelpers.GetUninitializedObject(type);
            var indices = (IEnumerable)type.GetProperty("Indices", BindingFlags.Public | BindingFlags.Instance)!.GetValue(instance);
            var unique = indices != null && indices.Cast<object>().Any(x => (x.GetType().GetProperty("Options")!.GetValue(x) as CreateIndexOptions)?.Unique == true);
            if (!unique) continue;

            if (Strategy(type, instance) != CreateStrategy.CreateOnGet) problems.Add($"{type.Name} declares a unique index but is not created on first access.");
        }

        Assert.True(problems.Count == 0, string.Join(Environment.NewLine, problems));
    }

    [Fact]
    public void TheScan_FindsTheApiKeyCollection()
    {
        Assert.Contains(typeof(ApiKeyRepositoryCollection), CollectionTypes());
    }

    private static IEnumerable<Type> CollectionTypes()
        => typeof(ApiKeyRepositoryCollection).Assembly.GetTypes().Where(x => x.IsClass && !x.IsAbstract && IsDiskCollection(x));

    private static bool IsDiskCollection(Type type)
    {
        for (var current = type.BaseType; current != null; current = current.BaseType)
        {
            if (current.IsGenericType && current.GetGenericTypeDefinition().FullName?.StartsWith("Tharga.MongoDB.Disk.DiskRepositoryCollectionBase`") == true) return true;
        }

        return false;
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
