using System.Diagnostics;
using System.Globalization;

using Npgsql;

using NpgsqlTypes;

// A deterministic volume seed with binary COPY. Usage: dotnet run --project tools/HomeBuild.Seed -- "<connection>"
// Keeps the fixed rows (the two developments and six units from the migrations) and replaces everything else.
var connectionString = args.Length > 0 ? args[0] : "Host=localhost;Database=homebuild;Username=homebuild;Password=homebuild";
const int Developments = 200, UnitsPerDevelopment = 250, PricesPerUnit = 3, ReservationsPerUnit = 4;
var random = new Random(20261130);
var now = new DateTimeOffset(2026, 11, 30, 12, 0, 0, TimeSpan.Zero);
var clock = Stopwatch.StartNew();

Guid NextGuid()
{
    Span<byte> bytes = stackalloc byte[16];
    random.NextBytes(bytes);
    bytes[7] = (byte)((bytes[7] & 0x0F) | 0x40); // version 4
    bytes[8] = (byte)((bytes[8] & 0x3F) | 0x80);
    return new Guid(bytes);
}

await using var connection = new NpgsqlConnection(connectionString);
await connection.OpenAsync();
string[] fixedDevelopments = ["0199a4f0-0000-7000-8000-000000000001", "0199a4f0-0000-7000-8000-000000000002"];
await using (var clean = new NpgsqlCommand("""
    DELETE FROM sales.reservations;
    UPDATE sales.units SET status = 'Available';
    DELETE FROM sales.units WHERE development_id <> ALL(@fixed);
    DELETE FROM catalogue.unit_prices;
    DELETE FROM catalogue.units WHERE development_id <> ALL(@fixed);
    DELETE FROM catalogue.developments WHERE id <> ALL(@fixed);
    """, connection))
{
    clean.Parameters.AddWithValue("fixed", fixedDevelopments.Select(Guid.Parse).ToArray());
    await clean.ExecuteNonQueryAsync();
}

var developments = Enumerable.Range(1, Developments).Select(i => (Id: NextGuid(), Name: $"Development {i:D3}", Strategy: i % 2 == 0 ? "percentage" : "fixed")).ToList();
await using (var copy = await connection.BeginBinaryImportAsync("COPY catalogue.developments (id, name, deposit_strategy) FROM STDIN (FORMAT BINARY)"))
{
    foreach (var d in developments)
    {
        await copy.StartRowAsync();
        await copy.WriteAsync(d.Id, NpgsqlDbType.Uuid);
        await copy.WriteAsync(d.Name, NpgsqlDbType.Varchar);
        await copy.WriteAsync(d.Strategy, NpgsqlDbType.Varchar);
    }

    await copy.CompleteAsync();
}

string[] finishes = ["oak floors", "quartz worktops", "stone floors", "underfloor heating", "balcony glazing"];
var units = new List<(Guid Id, Guid Development, int Plot, decimal Price, string Spec, string Status, string Name, string Description)>(Developments * UnitsPerDevelopment);
var prices = new List<(Guid Id, Guid Unit, Guid Development, decimal Price, DateTimeOffset At)>();
var reservations = new List<(Guid Id, Guid Unit, Guid Buyer, decimal Deposit, DateTimeOffset ReservedAt, DateTimeOffset ExpiresAt, string State)>();
foreach (var d in developments)
{
    for (var plot = 1; plot <= UnitsPerDevelopment; plot++)
    {
        var id = NextGuid();
        var price = 150_000m + random.Next(0, 400) * 1_000m;
        var balcony = random.Next(3) == 0;
        var spec = $"{{\"Bedrooms\":{random.Next(1, 6)},\"Bathrooms\":{random.Next(1, 4)},\"Balcony\":{(balcony ? "true" : "false")},\"Finishes\":[\"{finishes[random.Next(finishes.Length)]}\"]}}";
        for (var p = 0; p < PricesPerUnit; p++)
        {
            prices.Add((NextGuid(), id, d.Id, price - (PricesPerUnit - 1 - p) * 5_000m, now.AddDays(-30 * (PricesPerUnit - p))));
        }

        // Four reservations per unit, oldest first; only the last may be active.
        var status = "Available";
        for (var r = 0; r < ReservationsPerUnit; r++)
        {
            var reservedAt = now.AddDays(-10 * (ReservationsPerUnit - r) - random.Next(0, 5));
            var expiresAt = reservedAt.AddDays(7);
            string state;
            if (r < ReservationsPerUnit - 1)
            {
                state = random.Next(2) == 0 ? $"Expired|{expiresAt:O}" : $"Cancelled|{reservedAt.AddDays(1):O}";
            }
            else
            {
                var roll = random.Next(100);
                (state, status) = roll switch
                {
                    < 10 => ($"Held|{now.AddDays(5):O}", "Reserved"),            // active
                    < 15 => ($"Confirmed|{reservedAt.AddDays(2):O}", "Sold"),     // sold
                    < 18 => ($"Held|{now.AddDays(-2):O}", "Reserved"),           // stale: expiry should catch it
                    < 60 => ($"Expired|{expiresAt:O}", "Available"),
                    _ => ($"Cancelled|{reservedAt.AddDays(1):O}", "Available"),
                };
                if (state.StartsWith("Held", StringComparison.Ordinal))
                {
                    expiresAt = DateTimeOffset.Parse(state[5..], CultureInfo.InvariantCulture);
                }
            }

            reservations.Add((NextGuid(), id, NextGuid(), 1_000m, reservedAt, expiresAt, state));
        }

        var bedrooms = spec[12] - '0';
        var description = $"A {bedrooms}-bedroom home with {finishes[random.Next(finishes.Length)]}{(balcony ? " and a private balcony" : " and a garden")}.";
        units.Add((id, d.Id, plot, price, spec, status, $"Plot {plot}, development {d.Id.ToString()[..8]}", description));
    }
}

await using (var copy = await connection.BeginBinaryImportAsync("COPY catalogue.units (id, development_id, plot_number, plot_reference, price_amount, price_currency, specification, name, description) FROM STDIN (FORMAT BINARY)"))
{
    foreach (var u in units)
    {
        await copy.StartRowAsync();
        await copy.WriteAsync(u.Id, NpgsqlDbType.Uuid);
        await copy.WriteAsync(u.Development, NpgsqlDbType.Uuid);
        await copy.WriteAsync(u.Plot, NpgsqlDbType.Integer);
        await copy.WriteAsync(u.Plot, NpgsqlDbType.Integer);
        await copy.WriteAsync(u.Price, NpgsqlDbType.Numeric);
        await copy.WriteAsync("GBP", NpgsqlDbType.Varchar);
        await copy.WriteAsync(u.Spec, NpgsqlDbType.Jsonb);
        await copy.WriteAsync(u.Name, NpgsqlDbType.Varchar);
        await copy.WriteAsync(u.Description, NpgsqlDbType.Varchar);
    }

    await copy.CompleteAsync();
}

await using (var copy = await connection.BeginBinaryImportAsync("COPY sales.units (id, development_id, plot_number, plot_reference, price_amount, price_currency, status) FROM STDIN (FORMAT BINARY)"))
{
    foreach (var u in units)
    {
        await copy.StartRowAsync();
        await copy.WriteAsync(u.Id, NpgsqlDbType.Uuid);
        await copy.WriteAsync(u.Development, NpgsqlDbType.Uuid);
        await copy.WriteAsync(u.Plot, NpgsqlDbType.Integer);
        await copy.WriteAsync(u.Plot, NpgsqlDbType.Integer);
        await copy.WriteAsync(u.Price, NpgsqlDbType.Numeric);
        await copy.WriteAsync("GBP", NpgsqlDbType.Varchar);
        await copy.WriteAsync(u.Status, NpgsqlDbType.Varchar);
    }

    await copy.CompleteAsync();
}

await using (var copy = await connection.BeginBinaryImportAsync("COPY catalogue.unit_prices (id, unit_id, development_id, price_amount, price_currency, changed_at) FROM STDIN (FORMAT BINARY)"))
{
    foreach (var p in prices)
    {
        await copy.StartRowAsync();
        await copy.WriteAsync(p.Id, NpgsqlDbType.Uuid);
        await copy.WriteAsync(p.Unit, NpgsqlDbType.Uuid);
        await copy.WriteAsync(p.Development, NpgsqlDbType.Uuid);
        await copy.WriteAsync(p.Price, NpgsqlDbType.Numeric);
        await copy.WriteAsync("GBP", NpgsqlDbType.Varchar);
        await copy.WriteAsync(p.At, NpgsqlDbType.TimestampTz);
    }

    await copy.CompleteAsync();
}

await using (var copy = await connection.BeginBinaryImportAsync("COPY sales.reservations (id, unit_id, buyer_id, deposit_amount, deposit_currency, reserved_at, expires_at, state) FROM STDIN (FORMAT BINARY)"))
{
    foreach (var r in reservations)
    {
        await copy.StartRowAsync();
        await copy.WriteAsync(r.Id, NpgsqlDbType.Uuid);
        await copy.WriteAsync(r.Unit, NpgsqlDbType.Uuid);
        await copy.WriteAsync(r.Buyer, NpgsqlDbType.Uuid);
        await copy.WriteAsync(r.Deposit, NpgsqlDbType.Numeric);
        await copy.WriteAsync("GBP", NpgsqlDbType.Varchar);
        await copy.WriteAsync(r.ReservedAt, NpgsqlDbType.TimestampTz);
        await copy.WriteAsync(r.ExpiresAt, NpgsqlDbType.TimestampTz);
        await copy.WriteAsync(r.State, NpgsqlDbType.Varchar);
    }

    await copy.CompleteAsync();
}

// The seeded developments belong to 20 tenants (…8004-000000000001 to …020), round robin; their rows follow.
// The fixed rows keep the demo tenant from the migration. Runs as the owner (a superuser locally), so RLS doesn't apply.
await using (var tenants = new NpgsqlCommand("""
    UPDATE catalogue.developments d SET tenant_id = t.tenant_id
    FROM (SELECT id, ('0199a4f0-0000-7000-8004-' || lpad((1 + (row_number() OVER (ORDER BY id) - 1) % 20)::text, 12, '0'))::uuid AS tenant_id
          FROM catalogue.developments WHERE id <> ALL(@fixed)) t
    WHERE d.id = t.id;
    UPDATE catalogue.units u SET tenant_id = d.tenant_id FROM catalogue.developments d WHERE u.development_id = d.id AND d.id <> ALL(@fixed);
    UPDATE catalogue.unit_prices p SET tenant_id = d.tenant_id FROM catalogue.developments d WHERE p.development_id = d.id AND d.id <> ALL(@fixed);
    UPDATE sales.units u SET tenant_id = d.tenant_id FROM catalogue.developments d WHERE u.development_id = d.id AND d.id <> ALL(@fixed);
    UPDATE sales.reservations r SET tenant_id = u.tenant_id FROM sales.units u WHERE r.unit_id = u.id AND u.development_id <> ALL(@fixed);
    """, connection))
{
    tenants.Parameters.AddWithValue("fixed", fixedDevelopments.Select(Guid.Parse).ToArray());
    await tenants.ExecuteNonQueryAsync();
}

await using (var analyze = new NpgsqlCommand("ANALYZE", connection))
{
    await analyze.ExecuteNonQueryAsync();
}

Console.WriteLine($"Seeded {developments.Count} developments, {units.Count} units, {prices.Count} prices, {reservations.Count} reservations in {clock.Elapsed.TotalSeconds:F1} s.");