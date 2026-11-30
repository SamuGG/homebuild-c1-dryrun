namespace HomeBuild.Domain;

/// <summary>What a unit is: rooms, a balcony, and its finishes. Stored as JSON (C3 Lab 1).</summary>
public sealed record UnitSpecification(int Bedrooms, int Bathrooms, bool Balcony, IReadOnlyList<string> Finishes);
