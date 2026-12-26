# UI components (C5 Lab 3)

`src/HomeBuild.Web/Components/Ui/`. Each is keyboard-usable with visible focus and uses semantic HTML before ARIA; bUnit tests in `tests/HomeBuild.Web.Components.Tests`.

| Component | Renders | Parameters | Accessibility rule (tested) |
| --- | --- | --- | --- |
| `Button` | `<button>` | `Variant` (Primary, Secondary, Danger), `Disabled`, `Type` (default `button`), `OnClick`, `ChildContent`, extra attributes | native button, `type="button"` unless it submits; `disabled` attribute; `focus-visible` outline |
| `Badge` | `<span>` | `Tone` (Neutral, Success, Warning, Danger), `ChildContent` | the text states the status; colour is never the only signal |
| `Card` | `<section>` + `<h2>` | `Title`, `ChildContent` | the heading labels the section (`aria-labelledby`) |
| `PriceTag` | `<data value="…">` | `Amount`, `Currency` | machine-readable value; the text comes from `MoneyText`: `£250,000`, `£12,499.95`, `1,250 EUR`, whatever the server culture |
| `Pager` | `<nav>` with First / Next links | `BaseUrl`, `Next` (the API's cursor), `Label` | a named landmark; Next only when there is a cursor (C3's keyset paging has no previous or total) |
| `DataTable<TItem>` | `<table>` | `Caption`, `Columns`, `Items`, `Row`, `EmptyText` | caption and `<th scope="col">` headers |
| `Dialog` | native `<dialog>` | `Title`, `Open`, `OnClose`, `ChildContent` | `showModal()` gives the focus trap and Escape; the title gets focus; `OnClose` on Escape (`cancel`) |
| `UnitSummaryCard` | `Card` + `PriceTag` | `UnitId` | loads in `OnParametersSetAsync`, so a new `UnitId` shows the new unit |

`Dialog` imports `Dialog.razor.js` (`open`, `close`) through `IJSObjectReference`; every interop call is wrapped for `JSDisconnectedException` (BL0016).

Text token contrast (WCAG 2.2 AA, 4.5:1): white on `brand-600` 5.55, white on `brand-700` 7.61, `ink` on white 16.01, `ink-muted` on white 7.72, `brand-700` on white 7.61, `brand-900` on `brand-100` 10.08. `brand-500` on white is 3.94: not for text.
