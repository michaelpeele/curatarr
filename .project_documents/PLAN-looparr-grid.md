# Sprint grid — library grid and reporting UI

Status: ready for looparr execution. Sprint id `grid` (frontend).
Tasks: Bug #6 sticky bulk bar, Rules page Sync control, bug report button.

All three touch the web app. There is no frontend test runner: verification is `docker compose build
web` (TypeScript + Vite must pass), a sandbox rebuild, and a Playwright/DOM check against
`http://localhost:5174` with the served bundle hash confirmed (see `TESTING.md`).

## Bug #6 — multiselect bulk bar scrolls away

**Report (2026-11-19):** enter Multiselect, click **Select all**, then scroll the grid; the bulk
options (selected count, Select all/Clear, `Mark for library`, `Hide from Library`, Cancel, Apply)
disappear after the first scroll.

**Expected:** while Multiselect is active the bulk bar stays pinned/frozen and the selected actions
remain reachable.

**Files:** `Curatarr.Web/src/components/PosterGrid.tsx` (sticky filter toolbar, multiselect toggle,
bulk bar), `Curatarr.Web/src/components/BottomBar.tsx` (mobile bottom bar).

**Scope:**

- Pin the bulk bar below the sticky filter toolbar with an opaque background (theme token), a
  border, and an explicit `z-index` that keeps it above cards.
- Keep selection semantics unchanged: same keys (`libraryEntryKey()`), same Select all/Clear
  behaviour, same Mark/Hide pending rules, same single summary toast.
- Do not let the bar cover the toolbar controls or the mobile `BottomBar`; keep 44px touch targets.
- Close any open dropdown when the bar pins, consistent with the existing toolbar behaviour.

**Acceptance:**

- At 390×844 (3 columns) and desktop, after Select all and a long scroll, the bulk bar is still
  visible and operable; no overlap with `BottomBar` or the toolbar; selection count stays correct.
- Apply still batches with the existing APIs (representative id for Mark, all episode ids for Hide)
  and pending states still wait for Sync.
- No console errors; TS/Vite build green; bundle hash confirmed on the sandbox.

## Rules page Sync control

**Report (2026-11-20, `PROGRESS.md`):** add a Sync control next to the **Library** dropdown on the
Rules page so a rule application can be materialised without leaving the page.

**Files:** `Curatarr.Web/src/components/RulesPage.tsx`, `Curatarr.Web/src/App.tsx` (passes
`onReconcile` to `PosterGrid`/`BottomBar` today), `Curatarr.Web/src/components/BottomBar.tsx`
(behaviour to mirror).

**Scope:**

- Call the existing reconcile handler (`onReconcile`, i.e. `POST /api/reconcile`); do not add a new
  endpoint.
- Disable the control while syncing, and show the same success/error toast wording as the library
  toolbar, including the "Sync applies to all libraries" note where the bar shows it.
- Keep it admin-only by the same gate as the rest of the Rules page.
- After a successful Sync, refresh the rule page's data so applied counts reflect the reconcile.

**Acceptance:** sandbox: apply a rule with matches and press the new Sync control → symlinks
materialise, toast matches the library page, control disabled during the call, no console errors,
bundle hash confirmed. No prod change without approval.

## Bug report button

**Approved design (2026-11-20)** — see [`RESEARCH-bug-report-button.md`](./RESEARCH-bug-report-button.md)
and the published boards in `Curatarr.Web/public/mockups/bug-report/`.

- Placement: Option A — a slim global header row above `<main>` in the content column, with an
  icon-only pixel-art bug button at the far right (`title`/`aria-label` = "Report a bug").
- Panel: heading `Report a bug`, `Page` selector defaulting to the current friendly page label,
  `Details` textarea, `Send report` and `Cancel`; closes on outside click, Escape, or success.
- Page labels come from the existing `ViewKey` friendly labels in `Sidebar.tsx`; only the label is
  sent — never a URL, route, component name, or file extension.
- Screenshot: automatic capture of the page content only (panel and button excluded), with a
  text-only fallback that notes `screenshot unavailable` when capture fails or the canvas is tainted
  (TMDB poster CORS). No server-side browser capture.
- Intake: `POST /api/bug-reports` accepting `{page, details, screenshot?, capturedAt?}`, validating
  `page` against the label list, capping `details` length, capping decoded screenshot size (~1 MB,
  JPEG ~0.7), and recording the authenticated user. Store under the app-data volume
  (`/app/data/bug-reports/`, not source control) plus one `ActivityEvent` in category `User` so
  admins can see submissions.
- Add basic abuse protection (per-user/per-IP rate limit) before this is exposed beyond the tailnet;
  outside-tailnet submissions are out of scope.

**Files:** `Curatarr.Web/src/App.tsx` (header row), new components under
`Curatarr.Web/src/components/`, `Curatarr.Web/src/api/client.ts`,
`Curatarr.Engine/Data/Models.cs` if a stored record is needed, `Curatarr.Api/Program.cs` or a new
`BugReportEndpoints.cs`, and a new client dependency for capture (`html2canvas` is the documented
choice — confirm it is acceptable before adding it; `dom-to-image-more` is the fallback option).

**Acceptance:**

- Button visible on every page; panel opens and closes as specified; page selector defaults to the
  current page and lists friendly labels only.
- Report with and without a screenshot both reach storage; a tainted/failed capture still submits
  text and says so.
- Validation rejects unknown page labels, oversized details, and oversized screenshots; a Viewer
  cannot read other users' reports (admin review only).
- xUnit tests for the validation/limits and the activity record; sandbox browser check; bundle hash
  confirmed; `PROGRESS.md` updated.

## Sprint validation

The frontend validation task runs the project `sprintTestCommand` (`dotnet test`), which covers the
API/Engine regressions these changes could introduce. The UI checks above remain the real gate and
must be recorded.
