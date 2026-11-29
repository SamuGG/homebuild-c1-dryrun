using System.Reflection;
using Microsoft.AspNetCore.Http.Metadata;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;

namespace HomeBuild.Api.Tests;

/// <summary>C2 Lab 1: module and slice boundaries, checked by reflection (C6 replaces these with compiler-enforced ones).</summary>
public sealed class ModuleTests(WebApplicationFactory<Program> factory) : IClassFixture<WebApplicationFactory<Program>>
{
    private const string ModulesNamespace = "HomeBuild.Api.Modules.";
    private static readonly string[] Modules = ["Catalogue", "Sales"];
    private static readonly Type[] ApiTypes = typeof(Program).Assembly.GetTypes();

    [Fact]
    public void Program_maps_only_module_entry_points()
    {
        // C2 Lab 5: the OpenAPI document and the Scalar playground are the only routes outside a module.
        var endpoints = factory.Services.GetRequiredService<EndpointDataSource>().Endpoints.OfType<RouteEndpoint>()
            .Where(e => e.RoutePattern.RawText is not { } route
                || !(route.StartsWith("/openapi/", StringComparison.Ordinal) || route.StartsWith("/scalar", StringComparison.Ordinal)))
            .ToList();

        Assert.NotEmpty(endpoints);
        Assert.All(endpoints, e => Assert.Contains(
            e.Metadata.OfType<ITagsMetadata>().SelectMany(t => t.Tags), tag => Modules.Contains(tag)));
    }

    [Fact]
    public void Adding_a_slice_changes_one_folder()
    {
        var violations =
            from type in ApiTypes
            let slice = SliceOf(type)
            where slice is not null
            from used in ReferencedTypes(type)
            let usedSlice = SliceOf(used)
            where usedSlice is not null && usedSlice != slice
            select $"{type.FullName} ({slice}) uses {used.FullName} ({usedSlice})";

        Assert.Empty(violations.Distinct());
    }

    [Fact]
    public void Sales_does_not_reference_Catalogue_internals()
    {
        var violations =
            from type in ApiTypes
            where type.Namespace?.StartsWith(ModulesNamespace + "Sales", StringComparison.Ordinal) == true
            from used in ReferencedTypes(type)
            where used.Namespace?.StartsWith(ModulesNamespace + "Catalogue", StringComparison.Ordinal) == true && !used.IsVisible
            select $"{type.FullName} uses {used.FullName}";

        Assert.Empty(violations.Distinct());
    }

    // "HomeBuild.Api.Modules.<Module>.<Slice>" or null for anything outside a slice (module roots included).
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

    private static IEnumerable<Type> ReferencedTypes(Type type)
    {
        const BindingFlags all = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly;
        IEnumerable<Type> direct = [
            .. type.BaseType is { } b ? [b] : Array.Empty<Type>(),
            .. type.GetInterfaces(),
            .. type.GetFields(all).Select(f => f.FieldType),
            .. type.GetProperties(all).Select(p => p.PropertyType),
            .. type.GetMethods(all).SelectMany(m => m.GetParameters().Select(p => p.ParameterType).Append(m.ReturnType)),
            .. type.GetConstructors(all).SelectMany(c => c.GetParameters().Select(p => p.ParameterType)),
        ];
        return direct.SelectMany(Expand).Distinct();
    }

    private static IEnumerable<Type> Expand(Type type)
    {
        var t = type.IsByRef || type.IsArray || type.IsPointer ? type.GetElementType()! : type;
        yield return t;
        if (t.IsGenericType)
        {
            foreach (var arg in t.GetGenericArguments().SelectMany(Expand))
            {
                yield return arg;
            }
        }
    }
}
