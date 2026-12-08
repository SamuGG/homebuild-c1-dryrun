using Bunit;

using HomeBuild.Web.Components.Ui;

namespace HomeBuild.Web.Components.Tests;

public sealed class ButtonTests
{
    [Test]
    public async Task Renders_as_native_button_with_type_button()
    {
        await using var ctx = new BunitContext();
        var cut = ctx.Render<Button>(p => p.AddChildContent("Reserve"));

        var button = cut.Find("button");
        await Assert.That(button.GetAttribute("type")).IsEqualTo("button");
        await Assert.That(button.TextContent).IsEqualTo("Reserve");
    }
}