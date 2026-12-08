using HomeBuild.Api.Modules.Construction;
using HomeBuild.Domain.Construction;

using Microsoft.EntityFrameworkCore;

using Npgsql;

using static HomeBuild.Testing.TestData;

namespace HomeBuild.Api.Tests;

/// <summary>C7 Lab 1: the aggregate is one row, its milestones jsonb, versioned by one xmin.</summary>
[ClassDataSource<PostgresFixture>(Shared = SharedType.PerTestSession)]
public sealed class BuildProgressStoreTests(PostgresFixture postgres)
{
    private static ConstructionDbContext Context(string connection) => new(new DbContextOptionsBuilder<ConstructionDbContext>()
        .UseNpgsql(connection).UseSnakeCaseNamingConvention().Options);

    [Test]
    public async Task Build_progress_round_trips_as_one_row(CancellationToken cancellationToken)
    {
        var database = await postgres.NewDatabaseAsync();
        var progress = ABuildProgress().CompletedUpTo(Milestone.Roof).Started(Milestone.Roof).Build();
        await using (var db = Context(database))
        {
            db.BuildProgress.Add(progress);
            await db.SaveChangesAsync(cancellationToken);
        }

        await using (var db = Context(database))
        {
            var loaded = await db.BuildProgress.SingleAsync(b => b.UnitId == progress.UnitId, cancellationToken);
            await Assert.That(loaded.Milestones).IsEquivalentTo(progress.Milestones);
        }

        await using var connection = new NpgsqlConnection(database);
        await connection.OpenAsync(cancellationToken);
        await using var command = new NpgsqlCommand("SELECT count(*), max(jsonb_array_length(milestones)), max(milestones::text) FROM construction.build_progress WHERE unit_id = @unit", connection);
        command.Parameters.AddWithValue("unit", progress.UnitId.Value);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        await reader.ReadAsync(cancellationToken);
        TestContext.Current!.Output.WriteLine(reader.GetString(2));
        await Assert.That(reader.GetInt64(0)).IsEqualTo(1);
        await Assert.That(reader.GetInt32(1)).IsEqualTo(8);
    }
}