var builder = WebApplication.CreateBuilder(args);
var app = builder.Build();

app.MapGet("/developments", () => new[]
{
    new DevelopmentSummary(Guid.Parse("0199a4f0-0000-7000-8000-000000000001"), "Riverside Gardens"),
    new DevelopmentSummary(Guid.Parse("0199a4f0-0000-7000-8000-000000000002"), "Orchard Fields"),
});

app.Run();

internal sealed record DevelopmentSummary(Guid Id, string Name);
