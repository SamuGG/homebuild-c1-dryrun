using System.Data.Common;
using System.Net;

using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace Microsoft.Extensions.Hosting;

/// <summary>
/// C12 Lab 3: what a deployed copy needs behind a load balancer, each switched on by configuration only, so dev and the
/// tests behave as before.
/// <list type="bullet">
/// <item><c>Database:Password</c>: merged into <c>ConnectionStrings:HomeBuild</c>. ECS injects it from Secrets Manager,
/// so the password is never in a task definition, an environment listing or this repository.</item>
/// <item><c>ForwardedHeaders:KnownNetwork</c> (a CIDR): the load balancer's network. Requests forwarded from it keep the
/// client's address (C4's rate limiter) and scheme (cookies stay <c>Secure</c>).</item>
/// <item><c>DataProtection:SsmPrefix</c>: the key ring lives in SSM Parameter Store (SecureString, encrypted with KMS), so
/// every copy of an app decrypts the others' cookies and cursors.</item>
/// </list>
/// </summary>
public static class DeployedDefaults
{
    public static TBuilder AddDeployedDefaults<TBuilder>(this TBuilder builder) where TBuilder : IHostApplicationBuilder
    {
        ArgumentNullException.ThrowIfNull(builder);
        var configuration = builder.Configuration;

        if (configuration["Database:Password"] is { Length: > 0 } password
            && configuration.GetConnectionString("HomeBuild") is { Length: > 0 } connection)
        {
            var merged = new DbConnectionStringBuilder { ConnectionString = connection };
            merged["Password"] = password;
            configuration["ConnectionStrings:HomeBuild"] = merged.ConnectionString;
        }

        if (configuration["ForwardedHeaders:KnownNetwork"] is { Length: > 0 } network)
        {
            builder.Services.Configure<ForwardedHeadersOptions>(o =>
            {
                o.ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto;
                o.KnownIPNetworks.Clear();
                o.KnownProxies.Clear();
                o.KnownIPNetworks.Add(System.Net.IPNetwork.Parse(network));
            });
        }

        if (configuration["DataProtection:SsmPrefix"] is { Length: > 0 } prefix)
        {
            builder.Services.AddDataProtection()
                .SetApplicationName(builder.Environment.ApplicationName)
                .PersistKeysToAWSSystemsManager(prefix);
        }

        return builder;
    }

    /// <summary>First in the pipeline: everything after it sees the client's address and the original scheme.</summary>
    public static WebApplication UseDeployedForwardedHeaders(this WebApplication app)
    {
        ArgumentNullException.ThrowIfNull(app);
        if (app.Configuration["ForwardedHeaders:KnownNetwork"] is { Length: > 0 })
        {
            app.UseForwardedHeaders();
        }

        return app;
    }
}