# Curatarr — Pending Tests

> **How tests are run and updated:** [`TESTING.md`](./TESTING.md) is canonical. This file is the
> remaining-gap inventory only.

> **Note:** Coverage today is the `Curatarr.Tests` xUnit project plus shell suites
> (`test-api.sh`, `test-membership.sh`, `test-scan-pipeline.sh`, `test-schedules.sh`) and manual
> browser testing. The gaps below are scheduled as single-shot tasks in [`../plan.md`](../plan.md)
> (`sprint:tests`, context in `PLAN-looparr-tests.md`).

## ✅ High Priority — COMPLETED (2026-09-07)

- [x] **First-Boot Wizard backend e2e (HTTP driver)** — `e2e_bootstrap.py` via cookie jar:
  pre-boot `isBootstrapped=false` → `POST /api/bootstrap` 200 → auto-login → `me`=admin/Admin →
  post-boot `isBootstrapped=true` → library + 2 source roots persisted.
  **8/8 checks PASSED.**
- [x] **Wizard re-entry prevention (Test #2)** — restarted containers; `GET /api/bootstrapped`
  still `true` → main app shown, wizard NOT shown again.
- [x] **Wizard with existing users (Test #3)** — `POST /api/bootstrap` with an existing admin
  returns **400** `{"error":"Admin user already exists. Use the normal login flow."}` —
  one-shot guard holds.
- [x] **SQLite persistence (Test #4)** — after container restart, admin logs in with the
  bootstrap password, `/api/me` returns admin/Admin, 1 library present → all data intact in
  `curatarr_curatarr-data` volume.

### Remaining high-priority

- [x] **First-Boot Wizard full UI click-through (Test #5)** — real browser (Playwright 1.65.1 +
  system Chromium, headless) drove the 4-step React wizard
  (`Curatarr.Web/src/components/FirstBootWizard.tsx`): Account (`e2eadmin`, password >= 8 chars,
  media type "Show") → Sources ("TV Shows", `/media/tvshows`) → Paths (`/media` → `/media`) →
  Library ("TV Library", `/output/VirtualLibraries/TV`). "Finish & start" detached the wizard
  overlay; `GET /api/me` returned `{"email":"e2eadmin","roles":["Admin"]}` (landed signed in as
  Admin). Second `POST /api/bootstrap` from the same browser session returned HTTP 400
  `{"error":"Admin user already exists. Use the normal login flow."}` — one-shot guard holds.
  Screenshots `.looparr/browser-val/shots/step1-empty.png` … `step4.png`, `after-finish.png`;
  driver `.looparr/browser-val/wizard.js`. **PASSED (2026-11-27).**

> **Update 2026-11-14:** the `e2e_bootstrap.py` HTTP driver is gone; backend wizard
> coverage now lives in `test-api.sh` (section 0 + step 10), run against the sandbox
> (`docker-compose.sandbox.yml`). Verified: full suite (fresh), happy path (fresh),
> guard (seeded) — all passed.
>
> **Update 2026-11-27:** the full UI click-through (Test #5 above) has now also passed.

## ✅ Folder-Level Symlinks — completed (2026-11-14)

- [x] **Folder-symlink QA** (`/tmp/opencode/qa-symlink.sh`) — bootstrap → login →
  scan → approve one show episode row + movie → reconcile → `/output/Bluey → /media/Shows/Bluey`
  (folder link) + `/output/Arrival (2016)/Arrival.mkv` (per-file link) →
  unapprove + reconcile removes link → re-reconcile idempotent (no-op).
  **ALL CHECKS PASSED.**
- [x] **Movie per-file unchanged** — movie symlinks continue to be per-file, not folder
  (verified in same QA run).
- [x] **Double-approve idempotency** (`/tmp/opencode/qa-idempotent.sh`) — 3× same item:
  all HTTP 200, no unique-index violation. Unapprove: first call 200, subsequent 404.
  **PASSED.**
- [x] **Collision safety** (`/tmp/opencode/qa-collision2.sh`) — two episode rows for
  same show approved → reconcile → single folder symlink, both VLI rows recorded against
  it, no crash. **PASSED.**
- [x] **Broken-source reporting** — delete source file or directory → reconcile
  marks the record as `Broken`, no crash. **PASSED.**

### Remaining high-priority

- [x] **Folder-Level Symlinks browser validation** — real browser (Playwright 1.65.1 + system
  Chromium, headless) against the sandbox. Scan created 15,636 items across roots
  `/media/tvshows1` (Show) and `/media/movies` (Movie). One card per show:
  `/api/library-entries` total for TV Library = 190 show groups, exactly matching 190 distinct
  `showTitle` values among the 15,636 episode rows; grid footer reads "Scroll for more (190
  total)"; every materialized card on page 1 distinct (e.g. "3 Body Problem — 8 episodes ·
  1 season — Latest: S01E08"). Mark/Unmark: card button aria-label transitions "Mark for
  library" → "Marked — click Sync to add to the library; click to unmark" (pending strip on
  that card only) → "In this library — click to unmark" after Sync; unmark returns to
  "Mark for library". No partial badge appeared on any card in any state. Disk after Sync:
  `/tmp/curatarr-sandbox/output/VirtualLibraries/TV/3 Body Problem -> /media/tvshows1/3 Body
  Problem` (folder-level symlink); after Unmark + Sync the link is removed. Movies unchanged:
  one card per movie title; disk after Sync shows `Movies/12 Angry Men (1957)/` as a real
  directory containing the per-file symlink `12.Angry.Men.1957.1080p.ATVP.WEB-DL.H264-…mkv ->
  /media/movies/12 Angry Men (1957)/…`. Driver `.looparr/browser-val/grid.js`; screenshots
  `grid-shows-*.png`, `grid-movies-*.png`. **PASSED (2026-11-27).**

  Environment notes (2026-11-27): the earlier hand-off note "Screenshot automation not
  possible on this host" is stale — the host now has Playwright 1.65.1 globally installed
  plus system Chromium, and `cdn.playwright.dev` is reachable. Also required once:
  `/tmp/curatarr-sandbox/output` was root-owned 755 so the container (uid 1654) could not
  create symlinks; fixed with `sudo chown 1654:1654 /tmp/curatarr-sandbox/output`.

## Medium Priority

- [ ] **API endpoint smoke tests** — curl-based checks for each endpoint group:
  - Auth: register → login → me → logout
  - Invite flow: invite → accept → verify membership
  - Source roots: create → list → delete
  - Virtual libraries: create → add item → approve → reconcile
  - Path mappings: create → list → delete
- [ ] **SignalR scan progress** — open app, trigger scan, verify live progress panel updates
- [ ] **Path mapping correctness** — create `/media → /mnt/media` mapping, reconcile,
  verify symlink targets resolved through mapping
- [ ] **Role enforcement** — Viewer cannot approve/unapprove items in a library they
  don't own; Curator can; Admin bypasses

## Low Priority

- [ ] **Drift vs archived original** — confirm `/codebase/Curatarr/` matches
  `/codebase/archive/Curatarr/` for Engine + untouched frontend files
- [ ] **Cross-platform** — tested on Pi (aarch64) only; verify amd64 build works
- [ ] **Doctor agent** — `docker compose --profile doctor up --build -d` boots and can
  run `docker compose -f $COMPOSE_FILE ps`
- [ ] **Unit tests for Engine** — `LibraryScanner`, `SymlinkEngine`, `MetadataProvider`
  (no framework selected yet)

## How to run existing test scripts

```bash
cd /home/michaelpeele/ai-projects/Curatarr
./test-api.sh          # basic API smoke + wizard tests (FRESH instance only -- creates users)
./test-membership.sh   # membership / role tests
./test-scan-pipeline.sh# scan + reconcile pipeline tests

# Sandbox (recommended for test-api.sh): isolated staging stack, never touches prod
./scripts/sandbox-seed.sh                      # reset + seed sandbox DB from prod copy
./scripts/sandbox-seed.sh --null-ratings 1500  # ...+ demo backfill work for filter UI
./scripts/sandbox-seed.sh --no-salvage         # fresh prod clone, no sandbox detail salvage
docker compose -f docker-compose.sandbox.yml up -d
BASE=http://localhost:5001 ./test-api.sh                  # full suite
BASE=http://localhost:5001 WIZARD_ONLY=1 ./test-api.sh    # wizard tests only
docker compose -f docker-compose.sandbox.yml down         # stop (add -v to reset DB)
```
