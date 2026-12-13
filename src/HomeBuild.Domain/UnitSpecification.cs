namespace HomeBuild.Domain;

/// <summary>What a unit is: rooms, a balcony, and its finishes. Stored as JSON.</summary>
public sealed record UnitSpecification(int Bedrooms, int Bathrooms, bool Balcony, IReadOnlyList<string> Finishes);