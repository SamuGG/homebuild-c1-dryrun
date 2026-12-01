using Xunit.Sdk;
using Xunit.v3;

[assembly: TestCollectionOrderer(typeof(HomeBuild.Api.Tests.SeededOrderer))]
[assembly: TestClassOrderer(typeof(HomeBuild.Api.Tests.SeededOrderer))]
[assembly: TestMethodOrderer(typeof(HomeBuild.Api.Tests.SeededOrderer))]
[assembly: TestCaseOrderer(typeof(HomeBuild.Api.Tests.SeededOrderer))]

namespace HomeBuild.Api.Tests;

/// <summary>
/// C6 Lab 3: shuffles collections, classes, methods and cases with one seed, so hidden order dependencies show up. The seed
/// comes from HOMEBUILD_TEST_SEED (to replay a failure) or is random, and is printed once. xunit.v3 4.x orders in layers,
/// so the same orderer is registered at every level.
/// </summary>
public sealed class SeededOrderer : ITestCollectionOrderer, ITestClassOrderer, ITestMethodOrderer, ITestCaseOrderer
{
    // A long, folded to an int: CI passes its run ID, which overflows int (C6 Lab 3 bug: int.TryParse failed silently,
    // so CI printed a seed it hadn't used).
    public static readonly int Seed = long.TryParse(Environment.GetEnvironmentVariable("HOMEBUILD_TEST_SEED"), out var seed)
        ? (int)(seed % int.MaxValue)
        : Random.Shared.Next();

    private static int printed;

    private static IReadOnlyCollection<T> Shuffle<T>(IReadOnlyCollection<T> items, Func<T, string> key)
    {
        if (Interlocked.Exchange(ref printed, 1) == 0)
        {
            Console.WriteLine($"Test order seed: {Seed} (from HOMEBUILD_TEST_SEED={Environment.GetEnvironmentVariable("HOMEBUILD_TEST_SEED") ?? "unset, random"})");
        }

        // Sort by a stable key first, so the shuffle depends on the seed only, not on discovery order.
        var random = new Random(HashCode.Combine(Seed, items.Count));
        return [.. items.OrderBy(key, StringComparer.Ordinal).OrderBy(_ => random.Next())];
    }

    public IReadOnlyCollection<TTestCollection> OrderTestCollections<TTestCollection>(IReadOnlyCollection<TTestCollection> testCollections)
        where TTestCollection : ITestCollection => Shuffle(testCollections, c => c.UniqueID);

    // Classes and methods can be null here (xunit.v3 4.x: e.g. test cases without a class), so they sort first.
    public IReadOnlyCollection<TTestClass?> OrderTestClasses<TTestClass>(IReadOnlyCollection<TTestClass?> testClasses)
        where TTestClass : ITestClass => Shuffle(testClasses, c => c?.UniqueID ?? "");

    public IReadOnlyCollection<TTestMethod?> OrderTestMethods<TTestMethod>(IReadOnlyCollection<TTestMethod?> testMethods)
        where TTestMethod : ITestMethod => Shuffle(testMethods, m => m?.UniqueID ?? "");

    public IReadOnlyCollection<TTestCase> OrderTestCases<TTestCase>(IReadOnlyCollection<TTestCase> testCases)
        where TTestCase : notnull, ITestCase => Shuffle(testCases, c => c.UniqueID);
}
