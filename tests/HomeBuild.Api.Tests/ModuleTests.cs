using System.Reflection;

using Microsoft.AspNetCore.Http.Metadata;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;

namespace HomeBuild.Api.Tests;

/// <summary>C2 Lab 1: module and slice boundaries, checked by reflection (C6 replaces these with compiler-enforced ones).</summary>
[ClassDataSource<PostgresFixture>(Shared = SharedType.PerTestSession)]
public sealed class ModuleTests(PostgresFixture postgres)
{
    private const string ModulesNamespace = "HomeBuild.Api.Modules.";
    private static readonly string[] Modules = ["Catalogue", "Sales", "Construction", "Payments", "Notifications", "Extras", "Aftercare"]; // C9 Lab 6: Notifications maps /me/notifications; C10 Lab 1: Extras; Lab 3: Aftercare
    private static readonly Type[] ApiTypes = typeof(Program).Assembly.GetTypes();

    // The doc's helper (C2 Lab 1 step 7).
    const BindingFlags All = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance
        | BindingFlags.Static | BindingFlags.DeclaredOnly;

    static IEnumerable<Type> TypesUsedBy(Type type) =>
        type.GetFields(All).Select(f => f.FieldType)
            .Concat(type.GetProperties(All).Select(p => p.PropertyType))
            .Concat(type.GetConstructors(All).SelectMany(c => c.GetParameters()).Select(p => p.ParameterType))
            .Concat(type.GetMethods(All).SelectMany(m => m.GetParameters().Select(p => p.ParameterType).Append(m.ReturnType)))
            .SelectMany(Unwrap);

    static IEnumerable<Type> Unwrap(Type t) =>
        t.IsGenericType ? t.GetGenericArguments().SelectMany(Unwrap).Prepend(t) : [t];

    [Test]
    public async Task Program_maps_only_module_entry_points()
    {
        using var factory = await postgres.NewApiAsync();
        // C2 Lab 5: the OpenAPI document and the Scalar routes are the only ones outside a module; C4 Lab 3 adds /me (identity, not a module);
        // C11 Lab 1 adds the health probes (infrastructure, not a module).
        var endpoints = factory.Services.GetRequiredService<EndpointDataSource>().Endpoints.OfType<RouteEndpoint>()
            .Where(e => e.RoutePattern.RawText is not { } route
                || !(route.StartsWith("/openapi/", StringComparison.Ordinal) || route.StartsWith("/scalar", StringComparison.Ordinal) || route == "/me"
                    || route is "/alive" or "/ready"))
            .ToList();

        await Assert.That(endpoints).IsNotEmpty();
        foreach (var endpoint in endpoints)
        {
            await Assert.That(endpoint.Metadata.GetMetadata<ITagsMetadata>()?.Tags ?? []).Contains(tag => Modules.Contains(tag));
        }
    }

    [Test]
    public async Task Adding_a_slice_changes_one_folder()
    {
        var violations =
            from type in ApiTypes
            let slice = SliceOf(type)
            where slice is not null
            from used in TypesUsedBy(type)
            let usedSlice = SliceOf(used)
            where usedSlice is not null && usedSlice != slice
            select $"{type.FullName} ({slice}) uses {used.FullName} ({usedSlice})";

        await Assert.That(violations.Distinct()).IsEmpty();
    }

    [Test]
    public async Task Sales_does_not_reference_Catalogue_internals()
    {
        var violations =
            from type in ApiTypes
            where type.Namespace?.StartsWith(ModulesNamespace + "Sales", StringComparison.Ordinal) == true
            from used in TypesUsedBy(type)
            where used.Namespace?.StartsWith(ModulesNamespace + "Catalogue", StringComparison.Ordinal) == true && !used.IsVisible
            select $"{type.FullName} uses {used.FullName}";

        await Assert.That(violations.Distinct()).IsEmpty();
    }

    private static string? SliceOf(Type type)
    {
        var ns = type.Namespace;
        if (ns is null || !ns.StartsWith(ModulesNamespace, StringComparison.Ordinal))
        {
            return null;
        }

        var parts = ns[ModulesNamespace.Length..].Split('.');
        return parts.Length >= 2 ? $"{parts[0]}.{parts[1]}" : null;
    }
}