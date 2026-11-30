using Bunit;
using HomeBuild.Web.Components.Ui;
using Microsoft.AspNetCore.Components;

namespace HomeBuild.Web.Components.Tests;

/// <summary>C5 Lab 3: rendering, parameters, events and one accessibility rule per component.</summary>
public sealed class LibraryTests : BunitContext
{
    [Fact]
    public void Button_raises_OnClick_and_respects_Disabled()
    {
        var clicks = 0;
        var cut = Render<Button>(p => p.Add(b => b.OnClick, () => clicks++).AddChildContent("Go"));
        cut.Find("button").Click();
        Assert.Equal(1, clicks);

        cut.Render(p => p.Add(b => b.Disabled, true));
        Assert.True(cut.Find("button").HasAttribute("disabled")); // a11y: disabled is the native attribute, not just a style
    }

    [Fact]
    public void Button_has_a_visible_focus_style()
    {
        var cut = Render<Button>(p => p.AddChildContent("Go"));
        Assert.Contains("focus-visible:outline-2", cut.Find("button").ClassName, StringComparison.Ordinal);
    }

    [Fact]
    public void Badge_shows_its_text_so_colour_is_not_the_only_signal()
    {
        var cut = Render<Badge>(p => p.Add(b => b.Tone, BadgeTone.Success).AddChildContent("Available"));
        var span = cut.Find("span");
        Assert.Equal("Available", span.TextContent);
        Assert.Contains("text-brand-900", span.ClassName, StringComparison.Ordinal);
    }

    [Fact]
    public void Card_heading_labels_its_section()
    {
        var cut = Render<Card>(p => p.Add(c => c.Title, "Plot 1").AddChildContent("<p>details</p>"));
        var section = cut.Find("section");
        var heading = cut.Find("h2");
        Assert.Equal(heading.Id, section.GetAttribute("aria-labelledby"));
        Assert.Equal("Plot 1", heading.TextContent);
    }

    [Fact]
    public void PriceTag_formats_pounds_whatever_the_server_culture()
    {
        var previous = System.Globalization.CultureInfo.CurrentCulture;
        System.Globalization.CultureInfo.CurrentCulture = System.Globalization.CultureInfo.GetCultureInfo("es-ES");
        try
        {
            var cut = Render<PriceTag>(p => p.Add(t => t.Amount, 250_000m).Add(t => t.Currency, "GBP"));
            var data = cut.Find("data");
            Assert.Equal("£250,000", data.TextContent);
            Assert.Equal("250000", data.GetAttribute("value")); // a11y/machine-readable value
        }
        finally
        {
            System.Globalization.CultureInfo.CurrentCulture = previous;
        }
    }

    [Fact]
    public void Pager_shows_Next_only_when_there_is_a_cursor()
    {
        var cut = Render<Pager>(p => p.Add(x => x.BaseUrl, "/developments/1/units").Add(x => x.Next, "abc/+="));
        var links = cut.FindAll("a");
        Assert.Equal(["First", "Next"], links.Select(a => a.TextContent));
        Assert.Equal("/developments/1/units?after=abc%2F%2B%3D", links[1].GetAttribute("href"));
        Assert.Equal("Pages", cut.Find("nav").GetAttribute("aria-label")); // a11y: a named landmark

        cut.Render(p => p.Add(x => x.Next, null));
        Assert.Single(cut.FindAll("a"));
    }

    [Fact]
    public void DataTable_uses_column_headers_and_a_caption()
    {
        var cut = Render<DataTable<string>>(p => p
            .Add(t => t.Caption, "Units")
            .Add(t => t.Columns, ["Plot"])
            .Add(t => t.Items, ["1", "2"])
            .Add(t => t.Row, (RenderFragment<string>)(item => b => { b.OpenElement(0, "td"); b.AddContent(1, item); b.CloseElement(); })));

        Assert.Equal("col", cut.Find("th").GetAttribute("scope"));
        Assert.Equal("Units", cut.Find("caption").TextContent);
        Assert.Equal(2, cut.FindAll("tbody tr").Count);
    }

    [Fact]
    public void Dialog_calls_showModal_focuses_the_title_and_raises_OnClose_on_Escape()
    {
        var module = JSInterop.SetupModule("./Components/Ui/Dialog.razor.js");
        module.SetupVoid("open", _ => true);
        var closed = 0;

        var cut = Render<Dialog>(p => p.Add(d => d.Title, "Reserve plot 1").Add(d => d.Open, true).Add(d => d.OnClose, () => closed++));

        var open = module.VerifyInvoke("open");
        var titleId = cut.Find("h2").Id;
        Assert.Equal(titleId, open.Arguments[1]); // the module focuses the title
        Assert.Equal(titleId, cut.Find("dialog").GetAttribute("aria-labelledby"));

        cut.Find("dialog").TriggerEvent("oncancel", EventArgs.Empty); // what Escape fires on a modal <dialog>
        Assert.Equal(1, closed);
    }
}
