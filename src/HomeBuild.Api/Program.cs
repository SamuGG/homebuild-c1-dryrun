using HomeBuild.Api;
using HomeBuild.Api.Modules.Catalogue;
using HomeBuild.Api.Modules.Sales;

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

builder.Services.AddReservationOptions();
builder.Services.AddCatalogueModule();
builder.Services.AddSalesModule();
var app = builder.Build();

app.MapCatalogueModule();
app.MapSalesModule();

app.Run();
