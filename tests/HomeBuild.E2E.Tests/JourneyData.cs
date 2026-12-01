using Npgsql;

namespace HomeBuild.E2E.Tests;

/// <summary>C6 Lab 5: puts the journeys' unit back before each run (as the database owner, so RLS doesn't hide rows).</summary>
internal static class JourneyData
{
    public static readonly Guid JourneyUnit = Guid.Parse("0199a4f0-0000-7000-8001-000000000003"); // Riverside Gardens, plot 3

    public static async Task ResetAsync()
    {
        var owner = Environment.GetEnvironmentVariable("HOMEBUILD_E2E_OWNER_CONNECTION")
            ?? throw new InvalidOperationException("Set HOMEBUILD_E2E_OWNER_CONNECTION (the database owner's connection string).");
        await using var connection = new NpgsqlConnection(owner);
        await connection.OpenAsync();
        await using var reset = new NpgsqlCommand("""
            UPDATE sales.reservations SET state = 'Cancelled|' || to_char(now() AT TIME ZONE 'UTC', 'YYYY-MM-DD"T"HH24:MI:SS"+00:00"')
              WHERE unit_id = @unit AND status IN ('held', 'confirmed');
            UPDATE sales.units SET status = 'Available' WHERE id = @unit;
            """, connection);
        reset.Parameters.AddWithValue("unit", JourneyUnit);
        await reset.ExecuteNonQueryAsync();
    }
}
