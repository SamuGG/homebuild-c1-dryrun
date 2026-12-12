// C12 Lab 3: applies C3's migration bundles to a deployed database as its owner (the RDS master user), in CI's order,
// then gives homebuild_app (created NOLOGIN by the Tenancy migration) its login. Run as a one-off ECS task in the
// migration security group: nothing else can reach the database. ECS injects every secret from Secrets Manager.
//
// Environment: Database__Host, Database__Name, Owner__Username, Owner__Password (the RDS-managed master secret),
// App__Password (homebuild_app's secret). No value is ever printed.
using System.Diagnostics;

using Npgsql;

static string Required(string name) =>
    Environment.GetEnvironmentVariable(name) is { Length: > 0 } value
        ? value
        : throw new InvalidOperationException($"{name} is not set");

var owner = new NpgsqlConnectionStringBuilder
{
    Host = Required("Database__Host"),
    Database = Required("Database__Name"),
    Username = Required("Owner__Username"),
    Password = Required("Owner__Password"),
    SslMode = SslMode.Require,
}.ConnectionString;
var appPassword = Required("App__Password");

string[] order = ["catalogue", "sales", "tenancy", "construction", "payments", "idempotency", "extras", "aftercare", "contracts"];
var bundles = Path.Combine(AppContext.BaseDirectory, "bundles");
foreach (var name in order)
{
    Console.WriteLine($"applying {name}");
    // The connection string goes to the bundle as an argument inside this container only; the bundle doesn't log it.
    using var bundle = Process.Start(new ProcessStartInfo(Path.Combine(bundles, $"{name}-bundle"))
    {
        ArgumentList = { "--connection", owner },
    }) ?? throw new InvalidOperationException($"{name}-bundle didn't start");
    await bundle.WaitForExitAsync();
    if (bundle.ExitCode != 0)
    {
        Console.Error.WriteLine($"{name}-bundle failed with exit code {bundle.ExitCode}");
        return 1;
    }
}

// ALTER ROLE takes no parameters: the password is a literal, so allow only characters that can't end it.
if (!appPassword.All(char.IsAsciiLetterOrDigit))
{
    Console.Error.WriteLine("App__Password must be letters and digits only");
    return 1;
}

await using (var connection = new NpgsqlConnection(owner))
{
    await connection.OpenAsync();
    await using var alter = new NpgsqlCommand($"ALTER ROLE homebuild_app LOGIN PASSWORD '{appPassword}'", connection);
    await alter.ExecuteNonQueryAsync();
}

Console.WriteLine("homebuild_app can log in");
return 0;