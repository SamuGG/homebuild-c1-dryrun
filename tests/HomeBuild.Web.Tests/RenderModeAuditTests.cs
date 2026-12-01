using System.Reflection;
using Microsoft.AspNetCore.Components;

namespace HomeBuild.Web.Tests;

/// <summary>C5 Lab 6: the render-mode audit. Every interactive component costs a circuit, so each one is a decision.</summary>
public sealed class RenderModeAuditTests
{
    [Fact]
    // C6 Lab 5: plus the Development-only component gallery (it renders nothing elsewhere).
    public void Board_is_the_only_interactive_component()
    {
        // @rendermode on a component compiles to an attribute derived from RenderModeAttribute.
        var interactive = typeof(Program).Assembly.GetTypes()
            .Where(t => typeof(IComponent).IsAssignableFrom(t) && t.GetCustomAttributes(typeof(RenderModeAttribute), inherit: true).Length > 0)
            .Select(t => t.FullName)
            .ToList();

        Assert.Equal(["HomeBuild.Web.Components.Pages.Dev.ComponentGallery", "HomeBuild.Web.Components.Pages.Staff.Board"], interactive.Order(StringComparer.Ordinal));
    }
}
