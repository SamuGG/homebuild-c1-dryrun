using HomeBuild.Web.Api;
using HomeBuild.Web.Auth;
using HomeBuild.Web.Components;

var builder = WebApplication.CreateBuilder(args);
builder.AddServiceDefaults(); // C11 Lab 3: OpenTelemetry, service discovery, resilience (no retries for unsafe methods)

// Add services to the container.
builder.Services.AddRazorComponents()
    .AddInteractiveServerComponents();

// C5 Lab 1: the API's catalogue. Anonymous reads name the builder with X-Tenant-Id (C4 Lab 5), so the web app sends its tenant.
builder.Services.AddHttpClient<ICatalogueClient, CatalogueClient>(http =>
{
    http.BaseAddress = new Uri(builder.Configuration["Api:BaseUrl"] ?? throw new InvalidOperationException("Api:BaseUrl is not set."));
    http.DefaultRequestHeaders.Add("X-Tenant-Id", builder.Configuration["Api:TenantId"]);
});

builder.Services.AddBff(builder.Configuration, builder.Environment);
// C5 Lab 4: calls on behalf of the signed-in user carry their access token (attached server-side by AccessTokenHandler,
// which UserApi puts in front of the "api" client's pooled handler, in the caller's own scope).
builder.Services.AddHttpClient("api");
builder.Services.AddScoped<UserApi>();
builder.Services.AddScoped<IReservationsClient, ReservationsClient>();
builder.Services.AddScoped<IStaffUnitsClient, StaffUnitsClient>();
builder.Services.AddScoped<IProgressClient, ProgressClient>();
builder.Services.AddScoped<IExtrasClient, ExtrasClient>(); // C10 Lab 2
builder.Services.AddScoped<IAftercareClient, AftercareClient>(); // C10 Lab 3
builder.Services.AddScoped<FloorPlanClient>();
// C11 Lab 5: ready when the API answers. Its liveness, not its readiness: the API reports its own dependencies, and
// chaining readiness would take the web app out with every API dependency.
builder.Services.AddHealthChecks().AddReadinessCheck("api", async (sp, ct) =>
{
    // The check's two-second timeout cancels the request, retries included.
    using var http = sp.GetRequiredService<IHttpClientFactory>().CreateClient("health");
    http.BaseAddress = new Uri(builder.Configuration["Api:BaseUrl"]!);
    (await http.GetAsync(new Uri("alive", UriKind.Relative), ct)).EnsureSuccessStatusCode();
});

var app = builder.Build();
app.UseDeployedForwardedHeaders(); // C12 Lab 3: the load balancer ends TLS; the app sees https and the client

// Configure the HTTP request pipeline.
if (!app.Environment.IsDevelopment())
{
    app.UseExceptionHandler("/Error", createScopeForErrors: true);
    // The default HSTS value is 30 days. You may want to change this for production scenarios, see https://aka.ms/aspnetcore-hsts.
    app.UseHsts();
}
app.UseStatusCodePagesWithReExecute("/not-found", createScopeForStatusCodePages: true);
app.UseHttpsRedirection();

app.UseAuthentication();
app.UseAuthorization();
app.UseAntiforgery();

app.MapDefaultEndpoints(); // C11 Lab 5: /alive and /ready, anonymous
app.MapStaticAssets();
app.MapBffEndpoints();
app.MapFloorPlanEndpoints();
app.MapSnagPhotoEndpoints();
app.MapRazorComponents<App>()
    .AddInteractiveServerRenderMode();

app.Run();

// C5 Lab 1: visible to WebApplicationFactory<Program> in the tests.
public partial class Program;