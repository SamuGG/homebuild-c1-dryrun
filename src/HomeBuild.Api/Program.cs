using HomeBuild.Api.Health;
using HomeBuild.Api.Messaging;
using HomeBuild.Messaging;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.EntityFrameworkCore;
using HomeBuild.Api.Modules.Payments.StripeWebhook;
using System.Security.Claims;
using System.Diagnostics;
using System.Reflection;
using System.Threading.RateLimiting;
using Asp.Versioning;
using HomeBuild.Api;
using HomeBuild.Api.Auth;
using HomeBuild.Api.Modules.Catalogue;
using HomeBuild.Api.Modules.Sales;
using HomeBuild.Api.Modules.Construction;
using HomeBuild.Api.Modules.Payments;
using HomeBuild.Api.Modules.Aftercare;
using HomeBuild.Api.Modules.Extras;
using HomeBuild.Api.Modules.Notifications;
using HomeBuild.Api.Tenancy;
using Scalar.AspNetCore;

var builder = WebApplication.CreateBuilder(args);
// C4 Lab 7: outside Development, configuration and secrets come from SSM Parameter Store under /homebuild/{env}/.
if (!builder.Environment.IsDevelopment()
    && !builder.Environment.IsEnvironment("CI") // CI has no AWS credentials until C12's deploy role
    && Assembly.GetEntryAssembly()?.GetName().Name != "GetDocument.Insider")
{
    builder.Configuration.AddSystemsManager($"/homebuild/{builder.Environment.EnvironmentName.ToLowerInvariant()}/");
}
// C2 Lab 3: catch captive dependencies and missing registrations at startup, in every environment.
builder.Host.UseDefaultServiceProvider(o =>
{
    o.ValidateScopes = true;
    o.ValidateOnBuild = true;
});
if (builder.Environment.IsDevelopment())
{
    builder.Logging.AddJsonConsole(); // each log property becomes its own JSON field
}

// C4 Lab 6 finding: a 2 MB reservation body was accepted (Kestrel's default limit is about 30 MB). No HomeBuild request
// needs more than a few hundred bytes, so 64 KB leaves room; a larger body gets 413 before the JSON is read.
builder.WebHost.ConfigureKestrel(o => o.Limits.MaxRequestBodySize = 64 * 1024);
builder.Services.AddOpenApi("v1");
builder.Services.AddOpenApi("v2");
builder.Services.AddApiVersioning(o =>
{
    o.ReportApiVersions = true;
    o.Policies.Deprecate(1).Effective(new DateTimeOffset(2027, 2, 28, 0, 0, 0, TimeSpan.Zero));
    o.Policies.Sunset(1).Effective(new DateTimeOffset(2027, 5, 31, 0, 0, 0, TimeSpan.Zero));
}).AddApiExplorer(o =>
{
    o.GroupNameFormat = "'v'V";
    o.SubstituteApiVersionInUrl = true;
});
builder.Services.AddRateLimiter(o =>
{
    o.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
    // Per signed-in user (the token's sub), else per IP. Behind the BFF every call comes from the web server's address,
    // so a per-IP limit alone would be one limit shared by every buyer.
    o.AddPolicy("reservations", http => RateLimitPartition.GetFixedWindowLimiter(
        http.User.FindFirstValue("sub") is { } sub ? $"user:{sub}" : $"ip:{http.Connection.RemoteIpAddress?.ToString() ?? "unknown"}",
        _ => new FixedWindowRateLimiterOptions { PermitLimit = 10, Window = TimeSpan.FromMinutes(1) }));
    // Tell the client when to try again; the body uses the response's status, not a hard-coded 429.
    o.OnRejected = async (context, cancellationToken) =>
    {
        if (context.Lease.TryGetMetadata(MetadataName.RetryAfter, out var retryAfter))
        {
            context.HttpContext.Response.Headers.RetryAfter = ((int)Math.Ceiling(retryAfter.TotalSeconds)).ToString(System.Globalization.CultureInfo.InvariantCulture);
        }

        await context.HttpContext.RequestServices.GetRequiredService<IProblemDetailsService>().WriteAsync(new ProblemDetailsContext
        {
            HttpContext = context.HttpContext,
            ProblemDetails =
            {
                Status = context.HttpContext.Response.StatusCode,
                Title = "Too many reservation requests",
                Detail = "Try again after the time in the Retry-After header.",
            },
        });
    };
});
builder.AddServiceDefaults(); // C11 Lab 3: OpenTelemetry to the Aspire dashboard; Lab 5: /alive and /ready
builder.Services.AddValidation();
builder.Services.AddApiReadiness(); // C11 Lab 5
builder.Services.AddProblemDetails(o => o.CustomizeProblemDetails = c =>
    c.ProblemDetails.Extensions["traceId"] = Activity.Current?.Id ?? c.HttpContext.TraceIdentifier);
builder.Services.AddExceptionHandler<UnhandledExceptionHandler>();
builder.Services.AddReservationOptions();
builder.Services.AddHomeBuildAuthentication(builder.Configuration);
builder.Services.AddTenancy(builder.Configuration);
builder.Services.AddMessaging(builder.Configuration);
builder.Services.AddCatalogueModule(builder.Configuration);
builder.Services.AddSalesModule(builder.Configuration);
builder.Services.AddConstructionModule(builder.Configuration);
builder.Services.AddPaymentsModule(builder.Configuration);
builder.Services.AddExtrasModule(builder.Configuration);
builder.Services.AddAftercareModule(builder.Configuration);
builder.Services.AddNotificationsModule();
// C8 Lab 3: the shared idempotency table (its own schema); claims live in the database, so two API instances agree.
// C8 Lab 4: every context reports the transactions it opens, so external calls can refuse to run inside one.
builder.Services.AddScoped<HomeBuild.Payments.Infrastructure.OpenTransactions>();
builder.Services.AddScoped<HomeBuild.Payments.Infrastructure.TrackOpenTransactions>();
builder.Services.AddDbContext<HomeBuild.Api.Idempotency.IdempotencyDbContext>((sp, o) => o
    .UseNpgsql(builder.Configuration.GetConnectionString("HomeBuild"), npgsql => npgsql.EnableRetryOnFailure().MigrationsHistoryTable("__ef_migrations_history", "idempotency"))
    .UseSnakeCaseNamingConvention()
    .AddInterceptors(sp.GetRequiredService<HomeBuild.Payments.Infrastructure.TrackOpenTransactions>()));
builder.Services.TryAddSingleton(TimeProvider.System);

var app = builder.Build();
// C8 Lab 6: `-- reconcile --from … --to …` runs the reconciliation report and exits instead of serving requests.
if (args is ["reconcile", ..])
{
    return await HomeBuild.Api.Modules.Payments.Reconciliation.ReconcileCommand.RunAsync(app.Services, args[1..]);
}


// Pipeline order, outermost first:
app.UseDeployedForwardedHeaders(); // C12 Lab 3: before the rate limiter, which partitions by client address
app.UseExceptionHandler();   // first after forwarded headers, so it catches exceptions from everything after it and answers ProblemDetails
app.UseStatusCodePages();    // next, so a bare 4xx/5xx with no body (404 from routing, 405) still gets a ProblemDetails body
// then everything that depends on routing (authentication and authorisation join here in C4)
app.UseAuthentication();
app.UseRateLimiter();     // after authentication, so the reservations policy can partition by user
app.UseAuthorization();
app.UseMiddleware<TenantMiddleware>();
app.UseMiddleware<HomeBuild.Api.Idempotency.IdempotencyMiddleware>(); // C8 Lab 3: after auth and tenant, so their answers are never stored // C3 Lab 7: X-Tenant-Id into ITenantContext; 400 without it        // reads the endpoint's limiter policy, before the handler runs

// The contract and its playground, in Development and in CI (where Bruno runs against it).
if (app.Environment.IsDevelopment() || app.Environment.IsEnvironment("CI"))
{
    app.MapOpenApi().AllowAnonymous();
    app.MapScalarApiReference(o => o.AddDocument("v1").AddDocument("v2")).AllowAnonymous();
}

// C2 Lab 6: every route is versioned in the URL (/v1/..., /v2/...).
app.MapMe();

var versioned = app.NewVersionedApi().MapGroup("/v{version:apiVersion}").HasApiVersion(1).HasApiVersion(2);
versioned.MapCatalogueModule();
versioned.MapSalesModule();
versioned.MapConstructionModule();
versioned.MapPaymentsModule();
versioned.MapExtras(); // C10 Lab 1
versioned.MapBasket(); // C10 Lab 2
versioned.MapAftercare(); // C10 Lab 3
versioned.MapNotificationsModule(); // C9 Lab 6: GET /me/notifications
app.MapStripeWebhook(); // C8 Lab 2: unversioned, anonymous, signature-checked
app.MapAftercareClock(); // C10 Lab 6: /dev/clock, Debug builds in Development only (compiled out of Release)
app.MapDefaultEndpoints(); // C11 Lab 5: /alive and /ready, unversioned (no tenant), anonymous, not rate limited

app.Run();
return 0;