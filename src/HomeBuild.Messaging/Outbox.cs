using System.Diagnostics;
using System.Text.Json;

using Microsoft.EntityFrameworkCore;

namespace HomeBuild.Messaging;

/// <summary>
/// A message written in the same transaction as the change it reports, published later by <see cref="OutboxRelay{TContext}"/>.
/// One <c>outbox_messages</c> table per publishing module schema. No row-level security: the relay has no tenant and reads
/// every tenant's rows; the tenant travels in the payload.
/// </summary>
public sealed class OutboxMessage
{
    public Guid Id { get; init; }

    public string Type { get; init; } = "";

    public string Payload { get; init; } = "";

    public Guid TenantId { get; init; }

    public DateTimeOffset OccurredAt { get; init; }

    public DateTimeOffset? PublishedAt { get; set; }

    public int Attempts { get; set; }

    /// <summary>The W3C <c>traceparent</c> of the work that wrote the row; null when it wasn't traced.</summary>
    public string? TraceParent { get; init; }

    public static OutboxMessage Create<T>(string type, Guid tenantId, T payload, DateTimeOffset occurredAt) => new()
    {
        // Version 7: time-ordered, so the primary key index stays append-only. It becomes the message_id attribute that
        // consumers deduplicate on, so a republished row keeps its identity.
        Id = Guid.CreateVersion7(occurredAt),
        Type = type,
        Payload = JsonSerializer.Serialize(payload, MessageJson.Options),
        TenantId = tenantId,
        OccurredAt = occurredAt,
        TraceParent = Activity.Current is { IdFormat: ActivityIdFormat.W3C, Id: var context } ? context : null,
    };
}

public interface IHasOutbox
{
    DbSet<OutboxMessage> OutboxMessages { get; }

    /// <summary>The schema the outbox table lives in; the relay's SQL names it.</summary>
    string OutboxSchema { get; }
}

public static class MessageJson
{
    public static readonly JsonSerializerOptions Options = new(JsonSerializerDefaults.Web);
}

public static class OutboxModel
{
    public static void AddOutbox(this ModelBuilder modelBuilder) => modelBuilder.Entity<OutboxMessage>(o =>
    {
        o.ToTable("outbox_messages");
        o.HasKey(x => x.Id);
        o.Property(x => x.Type).HasMaxLength(64);
        o.Property(x => x.Payload).HasColumnType("jsonb");
        o.Property(x => x.TraceParent).HasColumnName("traceparent").HasMaxLength(55);
        // The relay's query: unpublished rows in order. Partial, so published rows (kept 7 days) don't bloat it.
        o.HasIndex(x => x.OccurredAt).HasFilter("published_at IS NULL").HasDatabaseName("ix_outbox_messages_unpublished");
    });
}