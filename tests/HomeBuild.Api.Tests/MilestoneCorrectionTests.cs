using System.Net;
using System.Net.Http.Json;

using Npgsql;

namespace HomeBuild.Api.Tests;

/// <summary>C7 Lab 4: an admin corrects a completed milestone's date with a reason; every change is audited.</summary>
[ClassDataSource<PostgresFixture>(Shared = SharedType.PerTestSession)]
public sealed class MilestoneCorrectionTests(PostgresFixture postgres)
{
    // Riverside plot 3: Foundations, Frame and Roof completed on 4 June, 4 July and 4 August 2026, by the seed.
    private const string Plot3 = "0199a4f0-0000-7000-8001-000000000003";

    [Test]
    [AsStaff("admin")]
    public async Task Correction_requires_reason_and_is_audited(CancellationToken cancellationToken)
    {
        using var api = await postgres.NewApiAsync();
        using var client = api.CreateClient();
        var url = $"/v2/units/{Plot3}/milestones/Frame/correction";
        var corrected = new DateTimeOffset(2026, 7, 10, 9, 0, 0, TimeSpan.Zero);

        using var noReason = await client.PostAsJsonAsync(url, new { completedAt = corrected }, cancellationToken);
        using var blankReason = await client.PostAsJsonAsync(url, new { completedAt = corrected, reason = "  " }, cancellationToken);
        using var afterNext = await client.PostAsJsonAsync(url, new { completedAt = corrected.AddMonths(2), reason = "typo" }, cancellationToken);
        using var ok = await client.PostAsJsonAsync(url, new { completedAt = corrected, reason = "Signed off on the 10th; entered late", completedBy = "someone-else" }, cancellationToken);

        await Assert.That(noReason.StatusCode).IsEqualTo(HttpStatusCode.UnprocessableEntity);
        await Assert.That(blankReason.StatusCode).IsEqualTo(HttpStatusCode.UnprocessableEntity);
        await Assert.That(afterNext.StatusCode).IsEqualTo(HttpStatusCode.UnprocessableEntity);
        await Assert.That(ok.StatusCode).IsEqualTo(HttpStatusCode.OK);
        var body = await ok.Content.ReadFromJsonAsync<Milestone>(cancellationToken);
        await Assert.That(body!.CompletedAt).IsEqualTo(corrected);
        await Assert.That(body.CompletedBy).IsEqualTo("site-manager"); // as seeded: a correction never changes who completed it

        await using var connection = new NpgsqlConnection(api.ConnectionString);
        await connection.OpenAsync(cancellationToken);
        await using var command = new NpgsqlCommand(
            "SELECT action, actor, reason, old_completed_at, new_completed_at, count(*) OVER () FROM construction.milestone_audit WHERE unit_id = @unit", connection);
        command.Parameters.AddWithValue("unit", Guid.Parse(Plot3));
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        await Assert.That(await reader.ReadAsync(cancellationToken)).IsTrue();
        await Assert.That(reader.GetInt64(5)).IsEqualTo(1); // the refused attempts left nothing
        await Assert.That(reader.GetString(0)).IsEqualTo("correct");
        await Assert.That(reader.GetString(1)).StartsWith("0199a4f0-0000-7000-8008-a");
        await Assert.That(reader.GetString(2)).IsEqualTo("Signed off on the 10th; entered late");
        await Assert.That(reader.GetFieldValue<DateTimeOffset>(3)).IsEqualTo(new DateTimeOffset(2026, 7, 4, 0, 0, 0, TimeSpan.Zero));
        await Assert.That(reader.GetFieldValue<DateTimeOffset>(4)).IsEqualTo(corrected);
    }

    private sealed record Milestone(string Status, DateTimeOffset? CompletedAt, string? CompletedBy);
}