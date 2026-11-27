# Bug 9 — pending hide double-click and add-pending stale view

Status: fixed and promoted 2026-11-20. Sandbox browser check passed, local prod
was promoted at `16:36:00Z`, and the public slot flip completed at `16:39:32Z`.
Bugs #7/#8 remain logged only.
Related: `ROADMAP.md` Bugs #9, `PROGRESS.md` UAT follow-up bullets.

Fix implemented in `Curatarr.Web/src/components/PosterGrid.tsx` and verified via
[workflow.md](../../workflow.md) sandbox-first.

## Reports

1. "if I click hide twice it hides from the page without clicking sync, I have
   to click sync for the title to reappear."
2. "updates for add to library pending sync don’t appear unless I refresh page.
   Hide works with #13 update."

Both reports touch pending-Sync UI state in
`Curatarr.Web/src/components/PosterGrid.tsx`. They share one theme: optimistic
state is patched for visuals, but view membership and pending-action direction
are computed from different fields.

## Symptom 1 — second hide click removes card before Sync

### Observed flow

1. In a normal library view, click the eye on a visible card.
2. Card stays visible with yellow pending-hide state (board 13 behavior).
3. Click the same eye again.
4. Card disappears immediately, before Sync.
5. Refresh or Sync brings it back.

### Root cause

`CardActions` derives the eye action from `hiddenState`, not from the actual
effective hidden flag:

- `hidden = hiddenState !== "visible"` (`PosterGrid.tsx:364`).
- A pending hide resolves to `hiddenState === "pending"` even though the server
  annotation still has `hidden === false`.
- `handleHideClick` (`PosterGrid.tsx:414-428`) sees `hidden === true` and calls
  `onUnhide()` with no confirm.
- `onUnhide` maps to `changeHidden(..., false)` (`PosterGrid.tsx:2519-2594`).
- `changeHidden(..., false)` patches local `hidden: true` while keeping a
  `hiddenAt` stamp (`PosterGrid.tsx:1839-1889`). Comment at lines 1845-1847 says
  pending unhide stays in Hidden until Sync. That rule is correct for an
  already-synced hidden item, but wrong for cancelling a pending hide that was
  never applied.
- In server-paged mode, `entries` filters out rows where `entry.hidden` is true
  (`PosterGrid.tsx:1552-1603`). Legacy mode filters through `hiddenFor(ids)`
  (`PosterGrid.tsx:1432-1433`, `1597-1602`). Either path removes the card now.
- The API call is `unhideItems`. Backend `RemoveHiddenItemsAsync`
  (`Curatarr.Api/Program.cs:1526+`) removes a `HiddenItem` row when the hide has
  not yet been reconciled, or sets `UnhideRequestedAt` when it has. So the
  second click cancels the pending hide on the server. Refresh then shows the
  card again because no effective hide remains.

The existing tooltip already says the second click should cancel:
`Hide requested — click Sync to apply; click to cancel`. Current behavior does
cancel on the server, but incorrectly flips local view membership to hidden.

### Fix direction

Add an explicit cancel-pending-hide action. When the eye click comes from a
pending hide in a normal (not Hidden) view:

- Clear the local `hiddenAt` stamp and keep `hidden === false`.
- Keep the pending-hide badge/strip off after the click.
- Still call `unhideItems` so the server row is cancelled.
- Do not call the current `changeHidden(..., false)` path, which sets
  `hidden: true`.
- Leave Hidden-view pending-unhide semantics unchanged: an already-hidden item
  stays hidden until Sync.

Preserve all existing `title` and `aria-label` strings and the gray/yellow/green
mapping from board 13.

## Symptom 2 — add-pending card absent from Library view until refresh

### Observed flow

1. From a server-paged grid, mark a title for the library.
2. Board 13 visuals (gold badge, strip, glow, bright poster) can appear where
   the card already sits.
3. Switch to or remain in Library view.
4. Newly marked title is missing until manual refresh or a refetch.

### Root cause

Approve is two-phase and the paged view is server-filtered:

- `pageParams` sends `view: "library"` and the server filters by approved state
  (`PosterGrid.tsx:1254-1267`;
  `Curatarr.Engine/LibraryGrid/LibraryEntriesQuery.cs:116-149`).
- `handleApprove` (`PosterGrid.tsx:1726-1742`) updates `approvedIds`, patches
  `approvedAt` on the existing paged entry, and toasts. It does not add the
  entry to `pagedEntries` view membership.
- Paged `entries` filters only by hidden state
  (`PosterGrid.tsx:1552-1603`). It does not consult optimistic `approvedIds`.
- Therefore the card remains absent from `view === "library"` and remains
  present in `view === "unmarked"` until a refetch.
- Bulk apply works because it calls `fetchPage(0, true)` and `loadFacets()`
  after the mark/hide calls (`PosterGrid.tsx:2160-2218`).

Hide works because paged `entries` filters directly on the patched
`entry.hidden`, and board 13 reads patched `hiddenAt`/`approvedAt`.

### Fix direction

Make paged view membership use the same optimistic approved set that drives the
badge:

- Library view: include an entry when either the server annotation or the
  optimistic approved set says it is approved.
- Unmarked view: exclude an entry when the optimistic approved set says it is
  approved.
- All and Hidden views: leave their current hidden-only filtering unchanged.
- Use the same representative item id already used by `markStateFor`,
  `handleApprove`, and `handleUnapprove` for movie and show cards.
- Keep the server annotation as the source after a refetch, so Sync semantics
  stay authoritative.

Alternative considered: call `fetchPage(0, true)` after every single approve.
That reuses the bulk path, but can reset the user's page/scroll position and
adds latency. Prefer the optimistic filter; refresh facets only if needed.

## Backend semantics to preserve

- `AddHiddenItemsAsync` (`Program.cs:1437+`) re-asserts hide by clearing
  `UnhideRequestedAt` when a hide row already exists.
- `RemoveHiddenItemsAsync` (`Program.cs:1526+`) cancels a hide not yet applied,
  or marks an applied hidden item as awaiting unhide until Sync.
- `LoadAnnotationsAsync` (`LibraryGridEndpoints.cs:205-244`) exposes effective
  hidden state plus the latest request stamp. A pending hide has `hidden=false`
  but a `hiddenAt` stamp.
- `reconcileStatus` (`PosterGrid.tsx:327-332`) keeps equal timestamps yellow,
  so request stamps must remain later than the last reconcile stamp until Sync.

## Verification plan after approval

1. Sandbox browser, server-paged grid:
   - Single Mark appears immediately in Library view with yellow pending state.
   - Single unmark disappears from Library view immediately.
   - Hide from a normal view still stays visible with yellow pending state.
   - Second eye click on a pending hide cancels it; card stays visible; no Sync
     needed.
   - Hidden view pending unhide still stays hidden until Sync.
   - Sync still flips pending yellow to synced green.
2. Repeat key flows in legacy (non-paged) mode if still reachable.
3. Check browser console for errors.
4. Then follow `workflow.md`: build once, sandbox gate, manual browser check,
   promote.

## Outcome

Fix approved and implemented. `cancelPendingHide` cancels a pending hide without
patching the card hidden, and paged Library/Unmarked views consult optimistic
approval membership. Sandbox browser checks passed with zero console errors.
Public root now serves `index-Bwf7dh0Y.js`.
