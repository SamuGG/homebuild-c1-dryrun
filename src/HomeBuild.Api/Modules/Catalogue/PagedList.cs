namespace HomeBuild.Api.Modules.Catalogue;

/// <summary>A page of results: <c>{ items, page, size, total }</c>. Page from 1, size 1 to 100.</summary>
internal sealed record PagedList<T>(IReadOnlyList<T> Items, int Page, int Size, int Total);
