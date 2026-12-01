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
        for (var i = 0; i < focusable.Length + 3; i++)
        {
            await page.Keyboard.PressAsync("Tab");
            var current = await page.EvaluateAsync<string[]>("""
                () => { const e = document.activeElement; const s = getComputedStyle(e);
                        return [(e.tagName + ':' + (e.textContent || e.getAttribute('aria-label') || e.id || '').trim()).slice(0, 60), s.outlineStyle + ' ' + s.outlineWidth]; }
                """);
            reached.Add((current[0], current[1]));
        }

        Assert.All(focusable, f => Assert.Contains(reached, r => r.Element == f));
        Assert.All(reached.Where(r => r.Element != "BODY:" && focusable.Contains(r.Element)), r => Assert.NotEqual("none 0px", r.Outline));
    }
}
