using Microsoft.Playwright;

namespace HomeBuild.E2E.Tests;

/// <summary>C6 Lab 5: C5's keyboard checklist, automated: every link and button reachable by Tab, each with visible focus.</summary>
internal static class Keyboard
{
    public static async Task AssertEverythingReachableWithVisibleFocusAsync(IPage page)
    {
        var focusable = await page.EvaluateAsync<string[]>("""
            () => [...document.querySelectorAll('a[href], button:not([disabled]), select, input:not([type=hidden]), textarea')]
              .filter(e => e.offsetParent !== null)
              .map(e => (e.tagName + ':' + (e.textContent || e.getAttribute('aria-label') || e.id || '').trim()).slice(0, 60))
            """);
        var reached = new List<(string Element, string Outline)>();
        await page.Locator("body").FocusAsync();
        // Two laps, not one: Blazor's <FocusOnNavigate> moves focus to the h1 once blazor.web.js starts, which can land
        // mid-walk and skip what comes before it. Tab wraps around the page, so the second lap still reaches the header.
        for (var i = 0; i < (focusable.Length * 2) + 3; i++)
        {
            await page.Keyboard.PressAsync("Tab");
            var current = await page.EvaluateAsync<string[]>("""
                () => { const e = document.activeElement; const s = getComputedStyle(e);
                        return [(e.tagName + ':' + (e.textContent || e.getAttribute('aria-label') || e.id || '').trim()).slice(0, 60), s.outlineStyle + ' ' + s.outlineWidth]; }
                """);
            reached.Add((current[0], current[1]));
        }

        // One report with every unreachable element and every missing outline, not just the first.
        using (Assert.Multiple())
        {
            foreach (var element in focusable)
            {
                await Assert.That(reached.Select(r => r.Element)).Contains(element);
            }

            foreach (var (element, outline) in reached.Where(r => r.Element != "BODY:" && focusable.Contains(r.Element)))
            {
                await Assert.That(outline).IsNotEqualTo("none 0px").Because($"{element} has no visible focus");
            }
        }
    }
}
