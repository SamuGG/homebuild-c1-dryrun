namespace HomeBuild.Domain;

/// <summary>C7 Lab 5: something that happened in the domain. The publisher doesn't know who reacts.</summary>
public interface IDomainEvent;

/// <summary>An aggregate that records events while it changes; they're dispatched after its transaction commits.</summary>
public interface IHasDomainEvents
{
    IReadOnlyList<IDomainEvent> DomainEvents { get; }

    void ClearDomainEvents();
}
