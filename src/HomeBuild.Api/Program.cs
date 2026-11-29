using System.Diagnostics;
using HomeBuild.Api;
using HomeBuild.Api.Modules.Catalogue;
using HomeBuild.Api.Modules.Sales;
using Scalar.AspNetCore;

var builder = WebApplication.CreateBuilder(args);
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

builder.Services.AddOpenApi();
builder.Services.AddValidation();
builder.Services.AddProblemDetails(o => o.CustomizeProblemDetails = c =>
    c.ProblemDetails.Extensions["traceId"] = Activity.Current?.Id ?? c.HttpContext.TraceIdentifier);
builder.Services.AddExceptionHandler<UnhandledExceptionHandler>();
builder.Services.AddReservationOptions();
builder.Services.AddCatalogueModule();
builder.Services.AddSalesModule();
var app = builder.Build();

// Pipeline order, outermost first:
app.UseExceptionHandler();   // first, so it catches exceptions from everything after it and answers 500 ProblemDetails
app.UseStatusCodePages();    // next, so a bare 4xx/5xx with no body (404 from routing, 405) still gets a ProblemDetails body
// then everything that depends on routing (the endpoints below; authentication and authorisation join here in C4)

// The contract and its playground, in Development and in CI (where Bruno runs against it).
if (app.Environment.IsDevelopment() || app.Environment.IsEnvironment("CI"))
{
    app.MapOpenApi();
    app.MapScalarApiReference();
}

app.MapCatalogueModule();
app.MapSalesModule();

app.Run();
