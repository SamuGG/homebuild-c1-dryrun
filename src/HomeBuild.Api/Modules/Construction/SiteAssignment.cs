using HomeBuild.Domain;

namespace HomeBuild.Api.Modules.Construction;

/// <summary>C7 Lab 4: a site manager (Cognito <c>sub</c>) assigned to a development. Seeded; no earlier course assigns staff.</summary>
internal sealed record SiteAssignment(string SiteManager, DevelopmentId DevelopmentId);
