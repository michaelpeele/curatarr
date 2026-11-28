# PLAN — D4 flip snapshot from the live active slot

Plan item: `plan.md` → **Sprint: packaging** (blue/green cutover).

## Problem

`scripts/d4-cutover.sh snapshot` froze prod, snapshotted `curatarr-data`, and
restarted prod. `up` seeded blue and green from that file, and `flip` switched
the edge to the verified standby. Any write made after `snapshot` — by the old
stack before `finish`, or by the active slot afterwards — existed only in the
active slot and was lost when the fresh slot took over. The 2026-11-28 run
showed this window: the snapshot was taken at 08:45 and the flip happened at
~08:49.

## Change

`flip` now refreshes the snapshot from the slot that is actually serving
traffic before switching:

1. `active_slot` / `standby_slot` read `state/cutover/active-slot`
   (default `blue`, so a missing file cannot break the script).
2. `snapshot_active_slot` copies `curatarr-$slot-data` with SQLite's **online
   backup API** from a read-`only` connection — the slot keeps serving, and the
   backup takes a consistent read lock, so no write-freeze or downtime is
   needed. `data-protection-keys` are re-copied and `verify_snapshot` runs
   (`integrity`, users, libraries, items) into `snapshot-check.txt`.
3. The standby's slot services are stopped (a failed stop is ignored so a
   not-yet-created slot still works), `restore_into_slot` reseeds its volume,
   and `promote.sh --flip --confirm-cutover` starts it rw, verifies, and flips
   the edge.

`snapshot` is unchanged: it still produces the initial file that `up` needs.
The flipping path no longer depends on writes frozen at the earlier snapshot.

## Verification

- `bash -n scripts/d4-cutover.sh` clean.
- `flip` keeps every precondition (`prepare`, `require_snapshot`) and still
  waits for the public URL after the flip.
- A real cutover re-run is a separate approved maintenance window; this change
  ships as code and is not exercised by a live flip here.

## Risks

- Re-running `flip` after a completed cutover is unchanged in intent but now
  also refreshes the snapshot first; rollback still requires the separate
  explicit `promote.sh --rollback --confirm-cutover` instruction.
