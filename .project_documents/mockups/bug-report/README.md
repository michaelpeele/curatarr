# Curatarr — bug report button mockups

Static review boards for `RESEARCH-bug-report-button.md`. No app code changed. No Tailscale/Funnel config changed.

## Approved direction

- Placement: global top-right header row, above `<main id="app-content">`.
- Icon: 16–20 px Atari-style pixel bug, icon-only, `title` and `aria-label` both `Report a bug`.
- Capture: automatic page-content capture. Omit the bug button, panel, and toast. Use a text-only fallback if capture or CORS fails.
- Page selector: friendly labels from `Sidebar.tsx` only. No URL, path, or component name.

## Boards

| # | Option | Change | Preview | Full size |
|---|--------|--------|---------|-----------|
| 00 | Current reference | No header, no bug button | [PNG](screenshots/00-current.png) | [SVG](00-current.svg) |
| 01 | Placement A — rest | Slim header row; icon-only bug button top right | [PNG](screenshots/01-header-rest.png) | [SVG](01-header-rest.svg) |
| 02 | Hover / focus | Gold focus ring and `Report a bug` tooltip | [PNG](screenshots/02-hover-focus.png) | [SVG](02-hover-focus.svg) |
| 03 | Panel open | Page selector, details, screenshot checkbox, Send/Cancel; capture outline | [PNG](screenshots/03-panel-open.png) | [SVG](03-panel-open.svg) |
| 04 | Text-only fallback | Screenshot unavailable note; report keeps page + details | [PNG](screenshots/04-text-fallback.png) | [SVG](04-text-fallback.svg) |
| 05 | Narrow viewport | Panel anchors under the header and stays inside the screen | [PNG](screenshots/05-narrow.png) | [SVG](05-narrow.svg) |
| 06 | Dark theme | Walnut panel on walnut page; gold ramp retained | [PNG](screenshots/06-dark.png) | [SVG](06-dark.svg) |

## Review

Pick one or more candidates. Open the full-size SVG or PNG for each. Select boxes in `index.html` then use **Copy approval list**.

Board `00` is for comparison only.

## Palette and semantics

Palette comes from `Curatarr.Web/src/theme/tokens.css`: page `#F7EFDD`, card `#FFFFFF`, border `#DCD3C2`, gold ramp `#F5E6C4` / `#E8C766` / `#D4AF37` / `#B8860B` / `#7A5C10`, walnut `#2B211A`, text-secondary `#6B5F52`, muted `#9A8F80`. Dark theme uses walnut surfaces with the same gold ramp.

Dashed gold outlines in boards `01`–`06` show the capture region. The panel overlays the page visually but sits outside the capture DOM.

Local gallery: `index.html`. Public mirror: `https://curatarr.tail0307d.ts.net/mockups/bug-report/` (live 2026-11-20).
