using HomeBuild.Domain;
using HomeBuild.Domain.Construction;

namespace HomeBuild.Api.Modules.Construction;

/// <summary>C7 Lab 4: every milestone change and correction, with who and when. Written in the same transaction as the change.</summary>
internal sealed record MilestoneAudit(Guid Id, UnitId UnitId, Milestone Milestone, string Action, string Actor, DateTimeOffset At,
    DateTimeOffset? OldCompletedAt = null, DateTimeOffset? NewCompletedAt = null, string? Reason = null);
