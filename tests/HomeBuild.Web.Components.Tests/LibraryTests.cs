using Bunit;

using HomeBuild.Web.Components.Ui;

using Microsoft.AspNetCore.Components;

namespace HomeBuild.Web.Components.Tests;

/// <summary>Rendering, parameters, events and one accessibility rule per component.</summary>
public sealed class LibraryTests
{
    [Test]
    public async Task Button_raises_OnClick_and_respects_Disabled()
    {
        await using var ctx = new BunitContext();
        var clicks = 0;
        var cut = ctx.Render<Button>(p => p.Add(b => b.OnClick, () => clicks++).AddChildContent("Go"));
        await cut.Find("button").ClickAsync();
        await Assert.That(clicks).IsEqualTo(1);

        cut.Render(p => p.Add(b => b.Disabled, true));
        await Assert.That(cut.Find("button").HasAttribute("disabled")).IsTrue(); // a11y: disabled is the native attribute, not just a style
    }

    [Test]
    public async Task Button_has_a_visible_focus_style()
    {
        await using var ctx = new BunitContext();
        var cut = ctx.Render<Button>(p => p.AddChildContent("Go"));
        await Assert.That(cut.Find("button").ClassName).Contains("focus-visible:outline-2");
    }

    [Test]
    public async Task Badge_shows_its_text_so_colour_is_not_the_only_signal()
    {
        await using var ctx = new BunitContext();
        var cut = ctx.Render<Badge>(p => p.Add(b => b.Tone, BadgeTone.Success).AddChildContent("Available"));
        var span = cut.Find("span");
        await Assert.That(span.TextContent).IsEqualTo("Available");
        await Assert.That(span.ClassName).Contains("text-brand-900");
    }

    [Test]
    public async Task Card_heading_labels_its_section()
    {
        await using var ctx = new BunitContext();
        var cut = ctx.Render<Card>(p => p.Add(c => c.Title, "Plot 1").AddChildContent("<p>details</p>"));
        var section = cut.Find("section");
        var heading = cut.Find("h2");
        await Assert.That(section.GetAttribute("aria-labelledby")).IsEqualTo(heading.Id);
        await Assert.That(heading.TextContent).IsEqualTo("Plot 1");
    }

    [Test]
    public async Task PriceTag_formats_pounds_whatever_the_server_culture()
    {
        await using var ctx = new BunitContext();
        var previous = System.Globalization.CultureInfo.CurrentCulture;
        System.Globalization.CultureInfo.CurrentCulture = System.Globalization.CultureInfo.GetCultureInfo("es-ES");
        try
        {
            var cut = ctx.Render<PriceTag>(p => p.Add(t => t.Amount, 250_000m).Add(t => t.Currency, "GBP"));
            var data = cut.Find("data");
            await Assert.That(data.TextContent).IsEqualTo("£250,000");
            await Assert.That(data.GetAttribute("value")).IsEqualTo("250000"); // a11y/machine-readable value
        }
        finally
        {
            System.Globalization.CultureInfo.CurrentCulture = previous;
        }
    }

    [Test]
    public async Task PriceTag_never_rounds_the_pence_away()
    {
        await using var ctx = new BunitContext();
        var cut = ctx.Render<PriceTag>(p => p.Add(t => t.Amount, 249_999.99m).Add(t => t.Currency, "GBP"));
        await Assert.That(cut.Find("data").TextContent).IsEqualTo("£249,999.99");
    }

    [Test]
    public async Task Pager_shows_Next_only_when_there_is_a_cursor()
    {
        await using var ctx = new BunitContext();
        var cut = ctx.Render<Pager>(p => p.Add(x => x.BaseUrl, "/developments/1/units").Add(x => x.Next, "abc/+="));
        var links = cut.FindAll("a");
        await Assert.That(links.Select(a => a.TextContent)).IsEquivalentTo(["First", "Next"]);
        await Assert.That(links[1].GetAttribute("href")).IsEqualTo("/developments/1/units?after=abc%2F%2B%3D");
        await Assert.That(cut.Find("nav").GetAttribute("aria-label")).IsEqualTo("Pages"); // a11y: a named landmark

        cut.Render(p => p.Add(x => x.Next, null));
        await Assert.That(cut.FindAll("a")).HasSingleItem();
    }

    [Test]
    public async Task DataTable_uses_column_headers_and_a_caption()
    {
        await using var ctx = new BunitContext();
        var cut = ctx.Render<DataTable<string>>(p => p
            .Add(t => t.Caption, "Units")
            .Add(t => t.Columns, ["Plot"])
            .Add(t => t.Items, ["1", "2"])
            .Add(t => t.Row, (RenderFragment<string>)(item => b => { b.OpenElement(0, "td"); b.AddContent(1, item); b.CloseElement(); })));

        await Assert.That(cut.Find("th").GetAttribute("scope")).IsEqualTo("col");
        await Assert.That(cut.Find("caption").TextContent).IsEqualTo("Units");
        await Assert.That(cut.FindAll("tbody tr").Count).IsEqualTo(2);
    }

    [Test]
    public async Task Dialog_calls_showModal_focuses_the_title_and_raises_OnClose_on_Escape()
    {
        await using var ctx = new BunitContext();
        var module = ctx.JSInterop.SetupModule("./Components/Ui/Dialog.razor.js");
        module.SetupVoid("open", _ => true);
        var closed = 0;

        var cut = ctx.Render<Dialog>(p => p.Add(d => d.Title, "Reserve plot 1").Add(d => d.Open, true).Add(d => d.OnClose, () => closed++));

        var open = module.VerifyInvoke("open");
        var titleId = cut.Find("h2").Id;
        await Assert.That(open.Arguments[1]).IsEqualTo(titleId); // the module focuses the title
        await Assert.That(cut.Find("dialog").GetAttribute("aria-labelledby")).IsEqualTo(titleId);

        await cut.Find("dialog").TriggerEventAsync("oncancel", EventArgs.Empty); // what Escape fires on a modal <dialog>
        await Assert.That(closed).IsEqualTo(1);
    }
}