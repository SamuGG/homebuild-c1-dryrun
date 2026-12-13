using HomeBuild.Domain;

namespace HomeBuild.Api.Modules.Construction.Diary;

/// <summary>One site diary entry for a unit; photos are S3 keys under <c>diary/{tenant}/{unit}/</c>.</summary>
internal sealed record DiaryEntry(Guid Id, UnitId UnitId, DateOnly Date, string Text, string Weather, List<string> PhotoKeys,
    string WrittenBy, DateTimeOffset WrittenAt);