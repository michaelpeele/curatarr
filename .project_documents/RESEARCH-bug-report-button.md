# Bug report button — mockups published for approval

Status: mockups published 2026-11-20 at `https://curatarr.tail0307d.ts.net/mockups/bug-report/index.html` and awaiting approval. No app code changed in this pass. This document records the design study requested on 2026-11-20. Implementation remains deferred until the mockups are approved. Review boards are in `mockups/bug-report/`.

Approved 2026-11-20:

- Placement: Option A, global top-right header row.
- Screenshot scope: automatic page-content capture, with the bug panel omitted and a text-only fallback if capture or CORS fails.

## Request

Add an icon-only bug report button using an Atari-style pixel bug. Clicking it opens a small drop-down/panel containing:

- A page selector for the page being reported.
- The selector defaults to the current page.
- Page names are friendly labels only: no URL, path, or file extension.
- A free-text field for the report.
- An optional automated screenshot of the page, without the bug report control or panel in the image.

The user asked for placement options for approval before implementation.

## Current UI structure

Relevant files:

- `Curatarr.Web/src/main.tsx` — `BrowserRouter` with explicit routes for password reset, invite acceptance, and email-change confirmation. Everything else uses the catch-all `*` route and renders `App`.
- `Curatarr.Web/src/App.tsx` — owns `view: ViewKey` and passes it to `Sidebar`. The `<main>` content switches on `view`. Page state is not URL-driven.
- `Curatarr.Web/src/components/Sidebar.tsx` — defines `ViewKey` and the friendly labels.
- `Curatarr.Web/src/components/BottomBar.tsx` — bottom action row with library dropdown, admin Scan/Sync/Schedule controls, email, and Sign out.
- `Curatarr.Web/src/theme/tokens.css` — theme colours and fonts. The mockup pass should reuse existing tokens.

`App.tsx` currently renders an outer flex row: `Sidebar` on the left, a content column on the right. The content column contains `<main>` followed by `BottomBar`. There is no global top header today. A slim header row can be added above `<main>` without changing page routing.

## Page selector data source

Use `ViewKey` and the friendly labels already defined in `Sidebar.tsx`. Recommended labels:

| ViewKey | Friendly label |
|---|---|
| `library` | Library |
| `calendar` | Calendar |
| `account` | Account |
| `sources` | Sources |
| `libraries` | Libraries |
| `rules` | Rules |
| `users` | Users |
| `settings-pathmappings` | Path Mappings |
| `settings-server` | Server |
| `settings-plex` | Plex |
| `settings-activity` | Activity |
| `settings-logs` | Logs |

The selector should default to the current `view`. It should send only the friendly label. It must not send a URL, route path, component name, or file extension.

## Placement options for approval

### Option A — global top-right header row (recommended)

Add a slim row above `<main>` in the content column. Place the bug icon at the far right.

Pros:

- Visible on every page without competing with page content.
- Not mixed into admin Scan/Sync/Schedule actions.
- Easy to keep outside a screenshot capture of `<main>`.
- Works with the existing flex layout; no router change.

Cons:

- Adds a small amount of vertical chrome to every page.
- Needs responsive treatment on narrow screens.

### Option B — floating bottom-right button

Pin a small icon button to the viewport bottom-right.

Pros:

- Always visible, including on long scrolling pages.
- Does not alter page layout.

Cons:

- Can overlap cards, toolbars, or `BottomBar` controls.
- Can be mistaken for a generic help or chat widget.
- Overlay exclusion in screenshots needs care.

### Option C — `BottomBar` action row

Put the icon beside the existing bottom controls.

Pros:

- No new layout row.
- Matches existing app chrome.

Cons:

- Mixes bug reporting with admin/library actions.
- Crowds mobile width.
- Less discoverable on tall pages.

### Option D — `Sidebar` footer

Put the icon at the bottom of the left navigation rail.

Pros:

- Always visible.
- Clearly global.

Cons:

- Small sidebar space, especially when collapsed or on mobile.
- Bug reporting is not navigation, so semantics are weaker.
- Overlay exclusion in screenshots is simple, but page context is less obvious.

Recommendation: Option A. It gives consistent page context, keeps the control out of the screenshot target, and avoids crowding existing controls.

## Panel behaviour

The panel should open from the icon and close on outside click, Escape, or successful submit.

Contents:

1. Heading: `Report a bug`.
2. Page selector labelled `Page`. Default to current friendly page name.
3. Textarea labelled `Details`. Free form, no template requirement.
4. Screenshot control, if enabled by the approved scope.
5. `Send report` and `Cancel` buttons.
6. Success and failure messages using the existing toast/pattern where possible.

Accessibility:

- The icon-only button needs `title` and `aria-label`, e.g. `Report a bug`.
- Use a real `<button>` and real `<label>` elements.
- Keep contrast within theme tokens.
- The icon should be decorative inside the button.

## Icon direction

Use a small pixel-art bug rendered as an inline SVG so colour and size follow theme tokens. Keep it icon-only in the UI. Suggested visual traits:

- 16–20 px square with crisp edges.
- Single current-colour fill or two-tone using muted text plus gold accent.
- Straight segments, blocky legs, and two antennae to read as Atari-era pixel art.
- No text label in the control; accessible label lives in `title` / `aria-label`.

Mockups should show the icon in the chosen placement at rest, hover/focus, and open-panel states.

## Screenshot feasibility

### Client-side capture — feasible

No screenshot library exists in `Curatarr.Web/package.json`. Current dependencies are React 18, `react-router-dom` 6, and `@microsoft/signalr` 8; there is no `html2canvas`, `dom-to-image`, `jspdf`, `puppeteer`, or `playwright`.

Recommended v1 approach:

- Add a small client-side capture library such as `html2canvas` or `dom-to-image-more`.
- Capture a dedicated page-content ref, e.g. `<main id="app-content">` or a `ref` passed to the capture helper.
- Render the bug panel outside that ref, or exclude it by element id/class.
- Use `useCORS: true` for `html2canvas`.
- Cap output around 1280 px wide, JPEG quality ~0.7, device pixel ratio <= 1.5, and max ~1 MB.
- If capture fails or the canvas is tainted, submit the text report with a `screenshot unavailable` note rather than blocking the user.

Important caveat: poster images come from TMDB (`https://image.tmdb.org/t/p/w500`, rewritten to `w185` in `PosterGrid.tsx`). Cross-origin images can taint a canvas if CORS headers are absent. TMDB generally sends permissive CORS headers, but this must be verified in the sandbox before committing to automatic capture. A fallback is required.

### Browser-native capture — not recommended

`getDisplayMedia` requires a permission prompt and lets the user choose a screen or window. It is not clean automated capture and can include unrelated windows.

### Server-side capture — not recommended for v1

Headless Playwright/Puppeteer would need a browser added to the web image plus session replay or a way to reproduce authenticated state. Too heavy for the first pass.

## Data flow and storage

No bug-report endpoint exists today.

Proposed v1 request:

```json
{
  "page": "Library",
  "details": "user text",
  "screenshot": "data:image/jpeg;base64,...",
  "capturedAt": "2026-11-20T00:00:00Z"
}
```

Endpoint: `POST /api/bug-reports`.

Server-side handling:

- Validate `page` against the friendly label list.
- Limit `details` length.
- Limit decoded screenshot size.
- Store under the existing app-data volume, not in source control.
- Record authenticated user id/email when available.
- Add rate limiting or basic abuse protection before public exposure.

Open decisions: admin review location, retention period, whether outside-tailnet users may submit reports, and abuse protection/rate limiting. Placement and screenshot scope are approved.

## Implementation sequence when picked up

1. Placement and screenshot scope are approved. Mockups are published in `mockups/bug-report/` and live at `https://curatarr.tail0307d.ts.net/mockups/bug-report/`.
2. Mockups follow the pending-Sync review pattern: static boards, PNG previews, README index, and a public gallery route.
3. Get approval on the mockups.
4. Add the icon and panel in the chosen placement.
5. Add the capture helper with a safe fallback.
6. Add the API endpoint and storage.
7. Build and promote through the sandbox-first workflow in `../workflow.md`.

## Related documents

- `ROADMAP.md` — UAT follow-up work and batch order.
- `PROGRESS.md` — UAT UI follow-ups and release history.
- `mockups/README.md` — pending-Sync visibility review boards.
- `mockups/bug-report/README.md` — bug report button review boards.
