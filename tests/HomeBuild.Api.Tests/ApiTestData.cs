using HomeBuild.Api.Modules.Catalogue;
using HomeBuild.Domain;

namespace HomeBuild.Api.Tests;

/// <summary>C6 Lab 1: builders for the API's own models (Catalogue's development is internal to the API).</summary>
internal static class ApiTestData
{
    public static DevelopmentBuilder ADevelopment() => new();
}

internal sealed class DevelopmentBuilder
{
    private DevelopmentId id = DevelopmentId.New();
    private string name = "Hillside Rise";
    private string depositStrategy = "fixed";

    public DevelopmentBuilder WithId(DevelopmentId value) { id = value; return this; }

    public DevelopmentBuilder Named(string value) { name = value; return this; }

    public DevelopmentBuilder WithPercentageDeposit() { depositStrategy = "percentage"; return this; }

    public Development Build() => new(id, name, depositStrategy);
}
