# Bug 10 — Add-to-library after pending hide removes card

Status: fixed in the shared tree. Sandbox verified, standby smoke passed, and approved
public flip completed `2026-11-20T17:32:49Z`.

## Report

Reported 2026-11-20 after bug 9 shipped:

> 9 fixed, similar bug, try clicking hide, add to library, confirm prompt. Assett disappears from page.

Interpretation: in the normal library grid, click the Hide eye on an unmarked card. The card stays visible with a yellow pending-hide state. Then click the Mark button (`Mark for library`). The confirmation prompt appears. After confirming, the card disappears from the page immediately. A refresh brings it back in its approved, visible state.

## Affected code

File: `Curatarr.Web/src/components/PosterGrid.tsx`.

`CardActions.handleMarkClick` (around lines 400-414):

- `markState === "unmarked"` reaches the library-switch branch because the hide request did not approve the item.
- `const hidden = hiddenState !== "visible"` is `true` for a pending hide.
- The confirmation text is:

  > Choosing Library removes this title from Hidden.
  >
  > Unhiding and the library change still need a Sync to take effect on disk and in Plex. Continue?

- On confirm, the component calls `onApproveAndUnhide()`.

Both card call sites wire `onApproveAndUnhide` to:

```ts
switchToLibrary(
  () => changeHidden(key, ids, false),
  () => handleApprove(itemOrGroup)
);
```

`switchToLibrary` calls the unhide helper first, then approval. `changeHidden(key, ids, false)` is designed for a genuinely hidden item. It patches the local entry with `hidden: true`, `hiddenAt: stamp`, and `unhideRequestedAt: stamp` so the card stays in the Hidden view until Sync.

## Root cause

A pending hide is still visible on disk and in the grid: server annotation `hidden === false`, with a `hiddenAt` request stamp. `hiddenStateFor` maps that to `"pending"` because a stamp exists while `hiddenFor(ids)` is false.

The Mark click treats that pending hide as if the title were already hidden. It runs the genuine-unhide path. That path patches local `hidden: true`. The paged `entries` filter excludes entries with `hidden: true` from All, Library, and Unmarked views. The card therefore vanishes before the API calls finish, and it stays absent until a refetch.

The server side would end in the correct state. `api.unhideItems` calls `RemoveHiddenItemsAsync`, which cancels a hide that Sync never applied. `api.approve` then adds the virtual-library row immediately. The defect is the optimistic local patch, not the backend state.

This is the same class of bug as bug 9. Bug 9 fixed the second Hide click by adding `cancelPendingHide`, which patches `hidden: false`, clears `hiddenAt`, calls `api.unhideItems`, and keeps the card visible. Bug 10 needs the same primitive on the Mark-to-Library path.

## Why the current confirmation is also wrong for this case

The confirmation says the title is in Hidden and that unhiding still needs Sync. For a pending hide that is false. The title is still visible; the hide request was never applied. Keeping this prompt would describe an operation that is not happening.

The fix should skip this confirmation when `hideRequested` is true. The existing confirmation must remain for genuinely hidden cards, including pending unhide in the Hidden view.

## Proposed fix

1. Add an explicit `onApproveAndCancelHide: () => void` prop to `CardActions`, `PosterCard`, and `ShowCard`.
2. In `CardActions.handleMarkClick`, before the existing `if (hidden)` branch, add a pending-hide branch:

   ```ts
   if (hideRequested) {
     onApproveAndCancelHide();
     return;
   }
   ```

3. For both movie and show cards, wire the new prop to:

   ```ts
   void switchToLibrary(
     () => cancelPendingHide(key, ids),
     () => handleApproveOrApproveShow(...)
   );
   ```

4. Keep the existing `onApproveAndUnhide` wiring unchanged for genuinely hidden cards.
5. Keep all `title` and `aria-label` strings, board-13 visuals, and gray/yellow/green semantics unchanged.

`cancelPendingHide` already exists from bug 9 and is the correct local/API primitive. It will produce its existing `Hide request cancelled` toast, followed by the normal `added to library` toast. If double toasts are unwanted, the helper can gain a quiet option, but that is not required for correctness.

## Verification results

Fixed in `Curatarr.Web/src/components/PosterGrid.tsx` only. Build succeeded, and the
`sandbox-only` gate passed at `2026-11-20T16:50:52Z`. Sandbox served
`/assets/index-B0vlF4Og.js`.

1. In All Movies, Hide on an unmarked card showed `HIDE PENDING SYNC`, gold badge/border/glow, and grayscale poster.
2. `Mark for library` fired no Hidden confirmation.
3. The card stayed visible immediately. The strip changed to `ADD PENDING SYNC`, the check became gold `Marked — click Sync to add to the library; click to unmark`, and poster brightness returned to normal.
4. Switching to Library Movies without refresh kept the card visible with `ADD PENDING SYNC`.
5. Show group `9-1-1` in `Peele's Kids TV Shows` passed the same hide-then-Mark check.
6. Hidden Movies still shows genuinely hidden synced cards. Clicking Mark on `12 Angry Men (1957)` still fired the exact Hidden confirmation and left the card hidden when dismissed.
7. No application console errors. The only entries were a stale public-domain `/api/me` 401 and two Playwright harness `dialog.dismiss` errors from the confirmation test.

Local images were retagged `ghcr.io/michaelpeele/curatarr-{api,web}:1.1.2` with no
registry push and no git tag. Standby blue was deployed from `:1.1.2` at
`2026-11-20T17:06:27Z` with routing unchanged. Standby smoke passed at
`2026-11-20T17:06:51Z`: `integrity_check=ok`, users=2, libraries=4, source items=82490.
Approved flip completed at `2026-11-20T17:32:49Z`. Active blue serves `:1.1.2`, green is
`1.1.1` standby, and the public URL serves `index-B0vlF4Og.js`. Public `/mockups/` returned 200.

## Completion

Bug 10 fix is implemented, sandbox-verified, and live on the public route. No Tailscale,
Funnel, or Caddy source config was changed.
