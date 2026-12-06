using Microsoft.EntityFrameworkCore;

namespace HomeBuild.Messaging;

/// <summary>
/// C9 Lab 3: messages a consumer has processed, keyed by the outbox row's ID (the <c>message_id</c> attribute, not SQS's own
/// ID, which changes when SNS delivers a republished row again). One <c>inbox_messages</c> table per consumer schema. The
/// row is inserted in the same transaction as the work, so a redelivered message hits the key and changes nothing.
/// </summary>
public sealed class InboxMessage
{
    public Guid MessageId { get; init; }

    public string Type { get; init; } = "";

    public DateTimeOffset ProcessedAt { get; init; }
}

public interface IHasInbox
{
    DbSet<InboxMessage> InboxMessages { get; }
}

public static class InboxModel
{
    public static void AddInbox(this ModelBuilder modelBuilder) => modelBuilder.Entity<InboxMessage>(i =>
    {
        i.ToTable("inbox_messages");
        i.HasKey(x => x.MessageId);
        i.Property(x => x.Type).HasMaxLength(64);
        i.HasIndex(x => x.ProcessedAt); // Lab 5's cleanup deletes rows older than the queues' retention
    });
}
