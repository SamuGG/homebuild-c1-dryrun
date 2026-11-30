using Bunit;
using HomeBuild.Web.Components.Ui;

namespace HomeBuild.Web.Components.Tests;

public sealed class ButtonTests : BunitContext
{
    [Fact]
    public void Renders_as_native_button_with_type_button()
    {
        var cut = Render<Button>(p => p.AddChildContent("Reserve"));

        var button = cut.Find("button");
        Assert.Equal("button", button.GetAttribute("type"));
        Assert.Equal("Reserve", button.TextContent);
    }
}
