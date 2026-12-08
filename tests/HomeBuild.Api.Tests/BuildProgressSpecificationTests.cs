using HomeBuild.Api.Modules.Construction;
using HomeBuild.Domain;
using HomeBuild.Domain.Construction;

using Microsoft.EntityFrameworkCore;

namespace HomeBuild.Api.Tests;

/// <summary>C7 Lab 3: the same specification in memory and in SQL, over the seeded demo rows.</summary>
[ClassDataSource<PostgresFixture>(Shared = SharedType.PerTestSession)]
public sealed class BuildProgressSpecificationTests(PostgresFixture postgres)
{
    // The seed plans a milestone a month from June 2026; mid-October, five are due. Units with 0, 2 and 3 done are behind.
    private static readonly DateOnly Today = new(2026, 10, 15);

    private static ConstructionDbContext Context(string connection) => new(new DbContextOptionsBuilder<ConstructionDbContext>()
        .UseNpgsql(connection).UseSnakeCaseNamingConvention().Options);

    public static IEnumerable<TestDataRow<string>> Specs()
    {
        yield return new("behind", DisplayName: "behind schedule");
        yield return new("handover", DisplayName: "ready for handover");
        yield return new("behind or handover", DisplayName: "behind or ready for handover");
        yield return new("not behind", DisplayName: "not behind schedule");
    }

    private static Specification<BuildProgress> Spec(string name) => name switch
    {
        "behind" => BuildProgressSpecifications.BehindSchedule(Today),
        "handover" => BuildProgressSpecifications.ReadyForHandover(),
        "behind or handover" => BuildProgressSpecifications.BehindSchedule(Today).Or(BuildProgressSpecifications.ReadyForHandover()),
        "not behind" => BuildProgressSpecifications.BehindSchedule(Today).Not(),
        _ => throw new ArgumentOutOfRangeException(nameof(name)),
    };

    [Test]
    public async Task Behind_schedule_spec_matches_in_memory_and_in_SQL(CancellationToken cancellationToken)
    {
        await using var db = Context(await postgres.NewDatabaseAsync());
        var spec = BuildProgressSpecifications.BehindSchedule(Today);

        var query = db.BuildProgress.AsNoTracking().Where(spec.Expression);
        TestContext.Current!.Output.WriteLine(query.ToQueryString());
        var inSql = await query.Select(b => b.UnitId).ToListAsync(cancellationToken);
        var all = await db.BuildProgress.AsNoTracking().ToListAsync(cancellationToken);
        var inMemory = all.Where(spec.IsSatisfiedBy).Select(b => b.UnitId).ToList();

        await Assert.That(all.Count).IsEqualTo(6);
        await Assert.That(inSql).IsEquivalentTo(inMemory);
        await Assert.That(inSql.Count).IsEqualTo(3);
    }

    [Test]
    [MethodDataSource(nameof(Specs))]
    public async Task Combined_specs_match_in_memory_and_in_SQL(string name, CancellationToken cancellationToken)
    {
        await using var db = Context(await postgres.NewDatabaseAsync());
        var spec = Spec(name);

        var inSql = await db.BuildProgress.AsNoTracking().Where(spec.Expression).Select(b => b.UnitId).ToListAsync(cancellationToken);
        var inMemory = (await db.BuildProgress.AsNoTracking().ToListAsync(cancellationToken)).Where(spec.IsSatisfiedBy).Select(b => b.UnitId).ToList();

        await Assert.That(inSql).IsEquivalentTo(inMemory);
    }
}