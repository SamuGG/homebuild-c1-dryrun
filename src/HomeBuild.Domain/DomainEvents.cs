namespace HomeBuild.Domain;

/// <summary>Something that happened in the domain. The publisher doesn't know who reacts.</summary>
public interface IDomainEvent;

/// <summary>An aggregate that records events while it changes; they're sent if, and only if, its transaction commits.</summary>
public interface IHasDomainEvents
{
    IReadOnlyList<IDomainEvent> DomainEvents { get; }

    void ClearDomainEvents();
}