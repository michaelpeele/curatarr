# Curatarr — pending Sync visibility mockups

Review boards for the UAT follow-up on hide/add pending states. These are static review artifacts. No app code changed.

## UAT items logged

1. **Rule page Sync button** — logged only. Add a Sync control next to the `Library` dropdown on `RulesPage.tsx`, reusing library-page toolbar behaviour from `BottomBar.tsx` (`onReconcile`, disabled while syncing, success/error toasts). No source change in this pass.
2. **Hide/add visibility** — current difference is icon colour only. Mockups below are for selection.

Each board shows two cards: **Night Shift** = hide pending Sync, **The Garden** = add pending Sync. Both states appear on every candidate.

## Other mockups

- **Bug report button** — [review boards](bug-report/index.html). Public mirror: `https://curatarr.tail0307d.ts.net/mockups/bug-report/` (live 2026-11-20). Placement and capture scope approved; static artifacts only, no app code changed.

## Approval

Pick one or more candidates. Open the full-size SVG or PNG for each. Select boxes in `index.html` then use **Copy approval list**.

Reference board `00` is for comparison only.

| # | Option | Change | Preview | Full size |
|---|--------|--------|---------|-----------|
| 00 | Current (reference) | Icon colour only | [PNG](screenshots/current.png) | [SVG](current.svg) |
| 01 | Brighter gold | `gold-300` icon on cream tint | [PNG](screenshots/brighter.png) | [SVG](brighter.svg) |
| 02 | In-theme badge | `gold-500` button, `gold-100` icon | [PNG](screenshots/badge.png) | [SVG](badge.svg) |
| 03 | Border highlight | Card frame turns `gold-600` with soft glow | [PNG](screenshots/border.png) | [SVG](border.svg) |
| 04 | Poster dim | Subtle walnut veil plus brighter icon | [PNG](screenshots/dim.png) | [SVG](dim.svg) |
| 05 | Overlay label | Top chip: `HIDE PENDING SYNC` / `ADD PENDING SYNC` | [PNG](screenshots/overlay.png) | [SVG](overlay.svg) |
| 06 | Status strip | Bottom band across poster with pending text | [PNG](screenshots/strip.png) | [SVG](strip.svg) |
| 07 | Inline caption | Text below action row: `Hide pending Sync` / `Add pending Sync` | [PNG](screenshots/caption.png) | [SVG](caption.svg) |
| 08 | Combined — recommended | Brighter icon + gold border + compact chip | [PNG](screenshots/combined.png) | [SVG](combined.svg) |
| 09 | Gray hide / bright add | Grayscale hide poster; slightly brighter add poster | [PNG](screenshots/grayscale.png) | [SVG](grayscale.svg) |
| 10 | 2+6+3+9 · +10% | Badge + strip + border + gray/bright; add poster +10% | [PNG](screenshots/combo10.png) | [SVG](combo10.svg) |
| 11 | 2+6+3+9 · +15% | Badge + strip + border + gray/bright; add poster +15% | [PNG](screenshots/combo11.png) | [SVG](combo11.svg) |
| 12 | 2+6+3+9 · +20% | Badge + strip + border + gray/bright; add poster +20% | [PNG](screenshots/combo12.png) | [SVG](combo12.svg) |
| 13 | 2+6+3+9 · +25% | Badge + strip + border + gray/bright; add poster +25% | [PNG](screenshots/combo13.png) | [SVG](combo13.svg) |

## Palette and semantics

Palette comes from `Curatarr.Web/src/theme/tokens.css`: page `#F7EFDD`, card `#FFFFFF`, border `#DCD3C2`, gold ramp `#F5E6C4` / `#E8C766` / `#D4AF37` / `#B8860B` / `#7A5C10`, walnut `#2B211A`, text `#2B211A`, muted `#9A8F80`. Dark theme keeps the gold warning ramp.

Legend on every board: gray = off, yellow = pending Sync, green = synced. The green state is not drawn on the sample cards; it stays in the legend for context.

Public review gallery: `https://curatarr.tail0307d.ts.net/mockups/`. The temporary local viewer on `:8014` was stopped; it was not part of the repository.
