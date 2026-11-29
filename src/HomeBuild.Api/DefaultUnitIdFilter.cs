namespace HomeBuild.Api;

/// <summary>Rejects a default (empty) <c>{unitId}</c> with 400 ProblemDetails before the handler runs.</summary>
internal static class DefaultUnitIdFilter
{
    public static TBuilder RejectDefaultUnitId<TBuilder>(this TBuilder builder)
        where TBuilder : IEndpointConventionBuilder =>
        builder.AddEndpointFilter(async (context, next) =>
            context.HttpContext.Request.RouteValues.TryGetValue("unitId", out var value)
            && Guid.TryParse(value as string, out var id) && id == Guid.Empty
                ? TypedResults.Problem(statusCode: 400, title: "Unit ID is empty")
                : await next(context));
}
