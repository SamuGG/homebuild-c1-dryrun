using HomeBuild.Domain;

namespace HomeBuild.Api.Modules.Catalogue;

/// <summary>A development. <paramref name="DepositStrategy"/> is the key of its minimum-deposit strategy ("fixed" or "percentage").</summary>
internal sealed record Development(DevelopmentId Id, string Name, string DepositStrategy);
