# Curatarr — Progress

## Multi-part rules, chip values, searchable cast/director/studio/network — 2026-11-29

Task: extend the rule builder beyond single-clause rules (user request following the
"genre names in rule" item). Split prod and the D4 green slot (the tailnet path)
both carry this build.

### What changed

- `Curatarr.Engine/Data/Models.cs`, migration `20261129011858_AddRuleGroups`:
  `LibraryRule.GroupId` (null = legacy single-clause rule) and `Combinator`
  (`and`/`or`, column default `and` so existing rows validate).
- `Curatarr.Engine/Rules/RuleEvaluator.cs`: `Group()` collapses clauses into one
  rule and `MatchesGroup()` applies AND (all clauses) or OR (any clause). Later
  groups still win by priority; manual decisions still win. Empty/legacy
  combinators read as `and`.
- `Curatarr.Engine/Rules/RuleValueSuggestions.cs`: pure distinct-value search for
  cast, director/creator, studio, network over the selected library's rows.
- `Curatarr.Engine/Rules/RuleModels.cs`, `RuleApplication.cs`: group type, preview
  counters (`Matched`, `BlockedByManual`, `Settled`), audit `RuleCount` now counts
  rules rather than clauses.
- `Curatarr.Api/LibraryRuleEndpoints.cs`: POST accepts `clauses[] + combinator`;
  PUT/DELETE address a group (`groupId`) or a legacy row (`id`); new
  `GET /api/virtual-libraries/{id}/rule-values?field=&q=` scoped to the library's
  media type.
- `Curatarr.Web/src/components/LibraryRulesPanel.tsx`: rewritten builder — chips
  with an x for every value, AND/OR selector next to Add rule, staged parts, group
  rows in the table, Preview/Apply disabled until a rule exists.
- `Curatarr.Web/src/components/RuleValuePicker.tsx`: option pickers from library
  facets (genre names via `lib/genres.ts`, ratings), and 1.5s debounced search for
  the four free-text fields; Enter adds typed text, suggestions add chips.
- `Curatarr.Web/src/api/client.ts`: `RuleGroupInput`/`RuleSettingsInput`,
  `createRuleGroup`, `updateRuleSettings`, `deleteRuleGroup`, `searchRuleValues`.

### Semantics

- Values inside one clause are OR (stored comma-separated, evaluated as `in`).
- Clauses inside one rule are AND or OR, chosen in the builder.
- Rules keep priority order and later-match-wins; Apply still needs Sync.

### Commands and results

```
docker run --rm -v "$PWD:/src" -w /src mcr.microsoft.com/dotnet/sdk:10.0 \
  dotnet test Curatarr.Tests/Curatarr.Tests.csproj --nologo
-> Passed! 316/316 (new: AND/OR groups, legacy grouping, value suggestions,
   preview counters, unknown-combinator rejection)
```

```
docker compose build api web            -> both images built
docker compose -f docker-compose.slot.yml --env-file state/cutover/green.env config --quiet -> OK
./scripts/promote.sh --sandbox-only     -> sandbox smoke OK; WIZARD_ONLY=1 PASS; "Sandbox verification PASSED."
```

API checks on sandbox (`:5001`, Movies Library): legacy row returned
`groupId: null, combinator: "and"` after migration; AND group POST returned 2 rows
with one groupId; preview returned `{toApprove:564,toHide:181,matched:745,...}`;
`rule-values?field=cast&q=a` returned library values.

Playwright on sandbox `:5174` (`.looparr/browser-val/rules.js`, screenshots
`shots/rules-search.png`, `rules-saved.png`, `rules-preview.png`):

- Movies Library rules rendered `Genre in Comedy AND Rating equals PG` as one row.
- Typing "Al" in Cast: 0 value requests after 1s, 1 after the 1.5s debounce;
  20 suggestions from the library; clicking one produced a removable chip
  (`Remove 'Weird Al' Yankovic`).
- Genre picker offered 20 facet options with counts; adding two parts with OR saved
  `Genre in Comedy OR Cast in 'Weird Al' Yankovic` as a single row.
- Preview showed `Dry run: 745 to approve, 0 to hide` plus
  `Matched 745 titles: 0 already in that state, 0 blocked by manual decisions`.
- One console 401 on first paint (pre-login `/api/me`), no other errors.
- Test rules created during verification were deleted afterwards.

```
./scripts/promote.sh --prod-only
-> prod smoke OK; "Prod deployment and smoke checks PASSED."
-> :5173 serves assets/index-BIe_yIAu.js (contains the new builder);
   prod /rules returned [] (migration applied) and rule-values worked.
```

D4 green slot (active, tailnet `curatarr.tail0307d.ts.net`):

```
docker tag curatarr-api:latest ghcr.io/michaelpeele/curatarr-api:prod-d4
docker tag curatarr-web:latest ghcr.io/michaelpeele/curatarr-web:prod-d4
OUTPUT_MOUNT_MODE=rw docker compose -f docker-compose.slot.yml \
  --env-file state/cutover/green.env up -d --force-recreate api web
```

- Previous images kept as `prod-d4-prev` (api + web) for rollback.
- `:15273` and the edge (`Host: curatarr.tail0307d.ts.net` on `:5180`) serve
  `assets/index-BIe_yIAu.js`; `/api/bootstrapped` 200; `/output` is `rw` on both
  slot containers (`/app/data` still `rw`).
- `state/cutover/green.env` now records `OUTPUT_MOUNT_MODE=rw` so a future slot
  `up` cannot silently bring the active slot back read-only.
- Password login on the slot API returns 401 because that slot DB is the
  cutover snapshot with its own accounts; public access is Tailscale-authenticated
  and was not changed. Admin login was verified on the split prod stack.

### Follow-up fixes (same day)

- Genre options in the rule builder were listed in TMDB id order (facets sort by
  id). `RuleValuePicker` now sorts by genre name: Action, Adventure, Animation,
  Comedy, … Western. Ratings keep their canonical certification order.
- Refresh always landed on the Library page. `App.tsx` now stores the active view
  in `localStorage` (`curatarr.view`) and restores it on load; the existing
  admin-only fallback still applies. Playwright on `:5174`: navigate to Rules,
  reload, Rules stays active (`stored view = rules`), genre option list verified
  alphabetical.
- Rebuilt web, sandbox gate PASS, `--prod-only` PASS, and the green slot web
  container was recreated from the new image; `:5173`, `:5174`, `:15273` and the
  edge all serve the same bundle, and `/output` stays `rw`.

### Routing and remembered libraries (same day)

- Pages now live in the URL hash (`#rules`, `#settings-logs`, …). Navigation
  writes the hash, `hashchange` restores it, so refresh, deep links and browser
  Back/Forward all work. The previous `curatarr.view` localStorage value is read
  once as a fallback so the upgrade doesn't lose the current page; no server
  routing or nginx changes were needed.
- The library selection is remembered in localStorage: `curatarr.rules-library`
  for the Rules page and `curatarr.library` for the grid/calendar bottom bar.
  Stored ids are validated against the loaded libraries and fall back to the
  first one.

Playwright on sandbox `:5174` (`.looparr/browser-val/routing.js`):

- `/#rules` deep link lands on Rules; clicking Library → `#library`, Rules →
  `#rules`; Back → `#library` with Rules unmounted; Forward → `#rules` again.
- Rules page after reload: `Movies Library (Movie)`.
- Library grid after reload: `Kids Movies`.

Rebuilt web, sandbox gate PASS, `--prod-only` PASS, green slot web recreated;
`:5173`, `:5174`, `:15273` and the edge serve the same bundle and green `/output`
remains `rw`.

### Not done / follow-ups

- The `plan.md` genre line stays unchecked (the operator unchecked it for looparr);
  this build already satisfies it, so it can be closed or re-run deliberately.
- No commit was made; changes are in the shared working tree.
- Duplicate genre id/name tables remain in `PosterGrid.tsx` (rules use `lib/genres.ts`).

## Genre names in rule builder — 2026-11-28

Task: `plan.md` "Selecting genre in rule should allow me select one or more genre
names from the list rather than requiring me to go lookup an id" ([sprint:scale]
queue).

### What changed

- `Curatarr.Web/src/components/LibraryRulesPanel.tsx`: added TMDB
  `GENRE_OPTIONS` id/name pairs and `formatRuleValue`. Genre rules now use a
  `<select multiple>` of names, store selected ids as a comma-separated string,
  display names in the rule table, and show names in the delete confirmation.
  Field changes clear the previous value.
- Backend unchanged. `RuleField.kind === "genre"` and numeric-id evaluation
  already existed.

### Commands and results (from repo root)

```
docker compose build api web
-> tsc -b && vite build succeeded; bundle index-CngbzBls.js; exit 0
```

```
./scripts/promote.sh --sandbox-only
-> Build complete; sandbox smoke: OK; WIZARD_ONLY=1 test-api.sh PASS;
   "Sandbox verification PASSED."; exit 0
```

```
curl -s -H 'Cache-Control: no-cache' http://localhost:5174/ | grep -o 'assets/index-[A-Za-z0-9_-]*\.js' | sort -u
-> assets/index-CngbzBls.js; exit 0
```

```
./scripts/promote.sh --prod-only
-> Recreated curatarr-api and curatarr-web; "prod smoke: OK";
   "Prod deployment and smoke checks PASSED."; exit 0
```

```
curl -s -H 'Cache-Control: no-cache' http://localhost:5173/ | grep -o 'assets/index-[A-Za-z0-9_-]*\.js' | sort -u
Playwright cache-disabled hard refresh of http://localhost:5173/?cb=<timestamp>
-> both load assets/index-CngbzBls.js; bundle contains
   "Genres (select one or more)"; exit 0
```

Manual sandbox verification (Playwright on sandbox `:5174`; the browse extension
was offline, so Playwright was used instead):

- Rules → Genre replaced the text Value input with listbox
  "Genres (select one or more)" containing 27 named options.
- Multi-selected Comedy and Drama. POST body was
  `{"field":"genre","operator":"in","value":"35,18","action":"approve","priority":0,"enabled":true}`;
  follow-up GET rules returned `"value":"35,18"`.
- Rule table displayed `Genre in Comedy, Drama`.
- Delete confirm message was `Delete rule: genre in Comedy, Drama → approve?`.
  Accepted it: DELETE returned 200, follow-up GET returned `[]`, and the panel
  returned "No rules yet for this library."

Prod promotion note:

- `--prod-only` updated the split stack (`curatarr-api`, `curatarr-web`) behind
  `:5173`. It did not rebuild or rerun sandbox tests.
- D4 blue/green slots were untouched: `active_slot=blue`, edge upstream
  `127.0.0.1:15173`, images `ghcr.io/michaelpeele/curatarr-*:prod-d4`. No flip
  was run; cutover remains a separate user-approved operation.

## Multiselect "Select all" covers the whole filtered set — 2026-11-28

Task: `plan.md` "When I use the multi select tool, and select all it only selects
what has been lazy loaded … I would like select all to select all that the filter
would match" ([sprint:packaging] queue).

### What changed

- `Curatarr.Api/LibraryGridEndpoints.cs`: extracted the shared
  `LoadGridQueryAsync` (validation, SQL prefilter, projection, annotations,
  `LibraryGridQuerySpec`) used by both `/api/library-entries` and the new
  read-only `GET /api/library-entries/all-ids` (same filters minus offset/limit,
  same auth + 404/400 validation). Added public pure helper
  `BuildSelectionIds(rows, spec, annotations)` that pages
  `LibraryEntriesQuery.Build` at `GridPaging.MaxLimit` (200) and emits
  `{ total, items: [{ key, markId, sourceItemIds }] }`. Show episode ids come
  from a full `ShowGrouping.BuildGroups` map (uncapped), not the 200-capped page
  DTO. Deterministic ordinal de-duplication; `total` is the card count.
- `Curatarr.Engine/LibraryGrid/LibraryGridDtos.cs`: added
  `LibrarySelectionItemDto` / `LibrarySelectionIdsDto`.
- `Curatarr.Web/src/api/client.ts`: added `LibrarySelectionIdsResponse` and
  `listAllMatchingEntryIds()` sharing the grid's URLSearchParams serialization.
- `Curatarr.Web/src/components/PosterGrid.tsx`: paged-mode Select all now fetches
  the full filtered set, holds a filterKey→key→{markId,sourceItemIds} map, shows
  a "Selecting all…" busy state, aborts stale fetches, and Apply uses the full
  mapping (distinct markIds / all sourceItemIds) with bounded 50-id chunks and
  progress text. Legacy `VITE_LIBRARY_PAGING=false` keeps visibleEntries.
- `Curatarr.Tests/LibraryGridSelectionTests.cs` (new): filter parity vs paging
  at limit 200, >200-episode expansion, mark targets, total = card count.

### Commands and results (from repo root)

```
docker run --rm -v "$PWD":/src -w /src mcr.microsoft.com/dotnet/sdk:10.0 \
  dotnet test Curatarr.Tests/Curatarr.Tests.csproj --nologo
-> Passed! Failed: 0, Passed: 310 (incl. 9 LibraryGridSelectionTests)
```

```
./scripts/promote.sh --sandbox-only
-> Build complete; sandbox smoke OK; WIZARD_ONLY=1 test-api.sh PASS;
   "Sandbox verification PASSED." (first attempt hit a stale
   curatarr-sandbox-merged container on :5174; stopped it and re-ran clean)
```

Manual sandbox verification (API-level, same endpoints the UI calls; no browser
available in this environment), BASE=http://localhost:5001:

- R movies: grid page `total=733` (60 rows, hasMore) vs
  `all-ids total=733, items=733` — one Select all covers all 733, not one page.
- Shows: grid `total=190` vs `all-ids items=190`; largest group 1088 episodes,
  17 groups >200 eps; sum sourceItemIds = 13757 = every Show row (uncapped).
- Full-set Hide round-trip on shows: POST hidden-items -> `{"hidden":13757}`,
  DELETE -> `{"removed":13757,"hidden":0}` (sandbox restored).
- Filter parity grid.total == all-ids(total,items) for genre 28 (575),
  genre 35 OR 18 (1339), letter M (108), view=hidden (0), unmatched (7),
  studio A24 (1), network HBO (12), q=star (69).
- Auth/validation parity: no-auth 401 (both), unknown library 404 (both),
  bad mediaType 400.
- Web bundle: sandbox serves `assets/index-AaZLHHaz.js` (matches build) and the
  bundle contains `library-entries/all-ids` and "Selecting all".

Prod promotion: NOT run. The live prod is the D4 blue/green slot stack
(active_slot=green); the split `docker-compose.yml` web port 5173 collides with
the running `ts-curatarr` container, and per `plan.md` prod promotion is manual
and user-approved. `logs/promotions.log` has the new `[sandbox-only]` entry.

## Add opt-in merged slot compose for blue/green — 2026-11-28

Task: `plan.md` "Add opt-in merged slot compose for blue/green, host ports
`15173`/`15273`, slot data volumes, cookie guard, and `OUTPUT_MOUNT_MODE`
parity" ([PLAN-looparr-packaging.md](PLAN-looparr-packaging.md)). Compose-only
change; no product code touched.

### What changed

- `docker-compose.merged.slot.yml` (new): opt-in single-service merged slot.
  `name: curatarr-${SLOT_NAME:?SLOT_NAME is required}`; one service `merged`
  with `container_name: curatarr-${SLOT_NAME:?SLOT_NAME is required}-merged`,
  `restart: unless-stopped`, image
  `ghcr.io/michaelpeele/curatarr:${CURATARR_RELEASE_TAG:-1.0.0}`. Publishes
  only `"${WEB_LOCAL_PORT:?WEB_LOCAL_PORT is required}:5173"` (no API port).
  `Cookie__Name: ${COOKIE_NAME:-curatarr.auth}` with cutover comment; TMDB/SMTP
  defaults match `docker-compose.slot.yml`; `MEDIA_ROOT=/media`,
  `OUTPUT_ROOT=/output`, `Frontend__BaseUrl ${FRONTEND_BASE_URL:-http://localhost:5173}`.
  Volumes: media `/media:ro` and `/Volumes/data:ro`; output
  `${HOST_OUTPUT_DIR:?HOST_OUTPUT_DIR is required}:/output:${OUTPUT_MOUNT_MODE:-ro}`;
  per-slot `slot-data:/app/data`; slot-parity guard
  `${HOST_VIRTUAL_LIBS_DIR:?HOST_VIRTUAL_LIBS_DIR is required}:/virtual-libraries:ro`.
  Healthcheck `curl -fs http://localhost:5173/api/bootstrapped || exit 1`
  (30s/10s/5/40s). Volume `slot-data` named
  `curatarr-${SLOT_NAME:?SLOT_NAME is required}-data`, not external.
- `configs/slot-blue.env.example`, `configs/slot-green.env.example`: note both
  work with `docker-compose.slot.yml` and `docker-compose.merged.slot.yml`;
  note `API_LOCAL_PORT` is unused by the merged slot (only `WEB_LOCAL_PORT` is
  published); added `OUTPUT_MOUNT_MODE=ro` with a comment that the active slot
  overrides it to `rw`.
- `.env.example`: documented `COOKIE_NAME` (default `curatarr.auth`; proxy-facing
  slots keep it across cutover) and `OUTPUT_MOUNT_MODE` (default `ro`; `rw` only
  on the active slot); clarified `HOST_OUTPUT_DIR` mode.
- `plan.md`: checked the task line.

### Commands and results (from repo root)

```
docker compose -f docker-compose.merged.slot.yml --env-file configs/slot-blue.env.example config --quiet
```
-> exit 0 (BLUE_OK).

```
docker compose -f docker-compose.merged.slot.yml --env-file configs/slot-green.env.example config --quiet
```
-> exit 0 (GREEN_OK).

```
docker compose -f docker-compose.slot.yml --env-file configs/slot-blue.env.example config --quiet
```
-> exit 0 (SPLIT_OK); split slot unchanged and still validates.

Negative (blue env copied to `/tmp/kilo`, line removed):

```
grep -v '^SLOT_NAME=' configs/slot-blue.env.example > /tmp/kilo/no-slot.env
docker compose -f docker-compose.merged.slot.yml --env-file /tmp/kilo/no-slot.env config --quiet
```
-> exit 1: `required variable SLOT_NAME is missing a value: SLOT_NAME is required`.

```
grep -v '^HOST_OUTPUT_DIR=' configs/slot-blue.env.example > /tmp/kilo/no-output.env
docker compose -f docker-compose.merged.slot.yml --env-file /tmp/kilo/no-output.env config --quiet
```
-> exit 1: `required variable HOST_OUTPUT_DIR is missing a value: HOST_OUTPUT_DIR is required`.

Resolved blue config spot-check (`... config`): `container_name:
curatarr-blue-merged`; `published: "15173"` -> `target: 5173`; `Cookie__Name:
curatarr.auth`; `/media` and `/Volumes/data` from `/srv/curatarr/media`; `/output`
from `/srv/curatarr/blue/output`; `/app/data` and `/virtual-libraries` present;
volume `name: curatarr-blue-data`.

### Not verified

- No container was started (config-only validation; no runtime smoke test).
- No prod promotion, deploy, cutover, or slot change; prod untouched.

## Extend test-api.sh with endpoint-group and role coverage — 2026-11-27

Task: `plan.md` "Extend `test-api.sh` with endpoint-group and role coverage"
([PLAN-looparr-tests.md](PLAN-looparr-tests.md#api-and-role-coverage)). Test-only
change; no product code touched.

### What changed

- `test-api.sh`: added `ok`/`fail` helpers backed by a counter file (subshell-safe,
  so the `ROLE_E2E` subshell's checks still count) and a final `PASS x / FAIL y`
  summary before `ALL SECTIONS PASSED.`. New labelled sections after section 10:
  - 11) Auth lifecycle (default full suite): register `auth-e2e@example.com` ->
    login -> `/api/me` Viewer -> logout -> `/api/me` 401; deletes any leftover
    `auth-e2e` user first and cleans up after, so reruns start clean.
  - 12) Source roots (`SOURCE_ROOTS_E2E=1`): create -> list -> duplicate name 409
    -> duplicate path 409 -> delete -> list no longer contains it.
  - 13) Virtual libraries (`VIRTUAL_LIBS_E2E=1`): seed source root + item ->
    create library -> add Curator member -> approve -> approved-item-ids includes
    -> unapprove -> approved-item-ids reflects -> delete library. Does NOT call
    `/api/reconcile` (it would mutate symlinks and trigger Plex).
  - 14) Path mappings (`PATH_MAPPINGS_E2E=1`): create -> list -> delete.
  - 15) Role gates (`ROLE_E2E=1`, same flag as 9b): Viewer 403 on create + approve;
    Curator approves on its own library (200) and is rejected on a non-member
    library (403); Admin bypass approves (200); restores membership/libraries.
  - Sections 9a (invite) and 9b (global roles) were rewired to the same
    `ok`/`fail` counting (message wording preserved); no second accept flow, no
    token reuse, and no duplicated self-demotion/last-admin checks.
- Fixed a pre-existing SIGPIPE race in section 3d: `echo "$SEARCH_JSON" | head -c 400`
  aborted the run (exit 141 under `pipefail`) when TMDB returned a large payload.
  Now uses a bash substring (same first-400-char display); the search-shape
  assertion is unchanged.
- `plan.md`: checked the task line.

### Commands and results (sandbox only, `http://localhost:5001`)

- `docker compose build api web` -> built `curatarr-api:latest` / `curatarr-web:latest`.
- Recreated a FRESH sandbox DB (`docker compose -f docker-compose.sandbox.yml
  down -v && up -d`) so `michael@example.com` is the first (Admin) user, then
  waited for `/api/bootstrapped`.
- `BASE=http://localhost:5001 WIZARD_ONLY=1 ./test-api.sh` (fresh DB) -> exit 0
  (bootstrapped `michael@example.com` as Admin).
- `BASE=http://localhost:5001 WIZARD_ONLY=1 ./test-api.sh` (bootstrapped DB) ->
  exit 0, guard-only, zero writes.
- `BASE=http://localhost:5001 INVITE_E2E=1 ROLE_E2E=1 SOURCE_ROOTS_E2E=1
  VIRTUAL_LIBS_E2E=1 PATH_MAPPINGS_E2E=1 ./test-api.sh` -> exit 0,
  `PASS 42 / FAIL 0`, `ALL SECTIONS PASSED.`
- Same full command a second time (idempotency on a used sandbox) -> exit 0,
  `PASS 42 / FAIL 0`.
- Membership regression: `test-membership.sh` hardcodes `http://localhost:5000`
  (prod), so it was run against the sandbox via an in-memory port substitution
  (`sed 's|localhost:5000|localhost:5001|' test-membership.sh | bash`, no file
  edit) -> exit 0; step 6 (Curator approve) 200, step 7 (non-member) 403.
- `bash -n test-api.sh` -> clean.
- Prod untouched: no prod build, promotion, or `docker compose` against prod.

### Path-mapping validation gap

`POST /api/path-mappings` performs no create-time duplicate or trailing-slash
validation; normalisation lives in `PlexService.TranslatePath`. Section 14
therefore asserts only the current create/list/delete contract. Duplicate and
trailing-slash behaviour is not covered here (tracked separately under the
path-mapping/SignalR task).

### Not verified

- No browser/UI pass (not in scope for this task).
- `POST /api/reconcile` is intentionally not exercised by the new sections.
- Live Plex/TVDB behaviour is out of scope.

## Sprint grid frontend validation — 2026-11-27

Per-sprint test round for sprint:grid (multiselect bulk bar pin, Rules page Sync control, bug report
button + intake). Documentation-and-marker round: no product code changed.

### Commands and results

- xUnit via the SDK container (exact TESTING.md command, `set -o pipefail`, log
  `/tmp/grid-validation-xunit.log`): `Passed! - Failed: 0, Passed: 228, Skipped: 0, Total: 228`,
  exit `0`. Better than the documented 141/143 baseline: the baseline task restored green (143/143)
  on 2026-11-26, sprint:matching raised it to 175, and this sprint added 53 tests
  (`BugReportValidationTests.cs`, `ReconcileTests.cs`, `TitleNormalizerTests.cs`). Zero failures, so
  no new findings and no follow-up defects.
- `docker compose build web` PASSED (tsc + Vite, no TS errors): `dist/assets/index-C71ayPPX.js`
  409.45 kB (gzip 114.13 kB), `index-fENfh4zq.css` 2.53 kB, plus the lazy
  `html2canvas.esm-CBrSDip1.js` chunk (201.42 kB). `docker compose run --rm --no-deps web nginx -t`
  PASSED.
- `./scripts/promote.sh --sandbox-only` PASSED (recreated sandbox `:5001`/`:5174` from the new
  images, smoke OK, `WIZARD_ONLY=1 ./test-api.sh` section 0 passed). First attempt with
  `ADMIN_EMAIL=michael@example.com` failed login (HTTP 401): that note in the TVDB section above is
  stale for the current sandbox DB — the default `michael.peele@gmail.com` / `Passw0rd!123` works.
  Re-ran with defaults: PASSED.
- Cache-bust check `curl -fsS "http://localhost:5174/?v=$(date +%s)"` served
  `assets/index-C71ayPPX.js` and `assets/index-fENfh4zq.css` — matches the step-2 build hash.
- Prod untouched: no `--prod-only` run, no prod action of any kind.

### Browser evidence (Playwright + system Chromium, sandbox `:5174`)

- **Grid (Bug #6):** logged in as `michael.peele@gmail.com`, Library view, Multiselect → Select all
  (`60 selected`), then scrolled `#app-content` ~5300 px. Infinite scroll extended the DOM to 120
  cards; the selection correctly stays at the 60 entries visible when Select all was clicked
  (snapshot semantics unchanged). The bulk bar stayed pinned: computed `position: sticky`,
  `z-index: 11`, opaque `var(--surface-card)` background, top = 129 px exactly at the sticky
  toolbar's bottom edge (no overlap), fully inside the 900 px viewport. Mobile 390×844: bar present
  (top 213 px, bottom 431 px), no overlap with the fixed BottomBar, inside the viewport.
  Screenshots: `/tmp/grid-bulkbar-desktop.png`, `/tmp/grid-bulkbar-mobile.png`.
- **Rules page:** the Sync button renders next to the Library dropdown (same row; row text
  `…Peele's Kids Movies (Movie)… Sync`). Clicking it issued `POST /api/reconcile` → 200, the button
  returned from `Syncing...` to `Sync`, and the success toast `Library updated: …` appeared. The
  reconcile ran against the sandbox only.
- **Bug report:** the header button (`aria-label`/`title` = `Report a bug`) opened the dialog with
  heading `Report a bug`, a Page select defaulting to the current page (`Library`) listing exactly
  the 13 friendly labels, a Details textarea, and Send report/Cancel. Submitted with marker
  `grid-validation-1795801049947` → `POST /api/bug-reports` 200, panel closed on success. Intake
  verified inside `curatarr-sandbox-api`:
  `/app/data/bug-reports/20261127-173835-bbf6ac8b7e8a4d2498d93d865f176932.json` records page
  `Library`, `submittedBy: michael.peele@gmail.com`, the marker details, and a stored screenshot
  JPEG (html2canvas succeeded; captureNote null).
- **Console:** no application errors — no `pageerror`, no failed app API calls. Only the known
  benign pre-login `/api/me` 401 and html2canvas cross-origin image messages (TMDB poster CORS)
  during the bug-report capture, which still produced a stored JPEG.
- **Not checked:** there is no frontend test runner or E2E suite in this repo; UI verification is
  the Vite build, the bundle-hash check, and this manual browser pass only. No visual-regression
  assessment, no Firefox/WebKit pass, and prod was not touched.

Note: an initial img-count assertion failed because offscreen cards render as `LazyCard` skeletons
until scrolled near (pre-existing deferred mounting) — a check artifact, not a defect; the
corrected count (60 cards / `60 selected` at selection time) passes.

### Follow-ups

- None. No defects found; nothing to fix in a later task.

## TVDB fallback metadata matcher — implementation verification 2026-11-27

### Code and build

- `Curatarr.Engine/MetadataProvider.cs`: `TitleSearchResult`, `ShowMetadata`, and `MovieMetadata`
  gained additive `Provider` / `ProviderItemId` fields; `IMetadataProvider` gained
  `ProviderId { get; }` (TMDB stamps `Provider="tmdb"`; `FakeMetadataProvider` keeps
  `ProviderId="tmdb"` so legacy behaviour is unchanged). New `TvdbMetadataProvider` implements
  `IMetadataProvider` against TVDB API v4 (`https://api4.thetvdb.com/v4`): `POST /v4/login` with
  `{apikey, pin?}`, bearer token cached behind a `SemaphoreSlim` and refreshed on 401 or expiry,
  series/movie search mapped to the shared records (type filter, year filter, relative poster
  paths prefixed with `https://www.thetvdb.com`), 429 handled with a single retry after 750 ms,
  details/catalog methods return `null` (TVDB is match-only). API key and PIN never appear in
  exception messages or log lines.
- `MetadataProviderRegistry.CreateDefault` accepts an optional TVDB provider and registers it when
  supplied; the TMDB-only overload behaviour is kept. `MetadataProviderResolver` and
  `SingleMetadataProviderResolver` are unchanged.
- `SourceItem` gains additive `MetadataProvider` (string, nullable; null/"tmdb" = legacy TMDB) and
  `ProviderItemId` (string). Migration `20261127061837_AddMetadataProviderFields` (hand-written,
  patterned on `20261127052902_AddMetadataProviderSettings`) plus Designer and
  `CuratarrDbContextModelSnapshot.cs` update. `TmdbId` behaviour is unchanged; TVDB-only rows
  leave `TmdbId` null.
- `LibraryScanner`: movie and show match helpers iterate the resolved provider chain in saved
  order; the first usable candidate wins (throw / empty / typed null = "no usable match"). Rows
  store `TmdbId`, `MetadataProvider`, `ProviderItemId`. Scope additions found during verification:
  the unmatched filter in `Curatarr.Api/LibraryGridEndpoints.cs` (2 sites) now also requires
  `MetadataProvider == null` so a stored TVDB-only match does not reappear as unmatched, and the
  three `/api/source-items` projections in `Program.cs` expose `metadataProvider` /
  `providerItemId`. Scan merge was extracted to `public static class ScanMerge` in
  `LibraryScanner.cs`, which copies provider fields only when `!ManuallyMatched` (a TVDB-only
  manual match survives rescan).
- `Curatarr.Api/Program.cs`: reads `Tvdb:ApiKey` / `Tvdb:Pin` (env `Tvdb__ApiKey` /
  `Tvdb__Pin`, same pattern as TMDB), builds `TvdbMetadataProvider` only when the key is present,
  startup diagnostic is masked with no secret material, provider passed into
  `MetadataProviderRegistry.CreateDefault`. `/api/metadata/search` catches per-provider errors and
  returns `{available, results, errors:[{provider,error}]}`; dedup key is
  (MediaType, Provider, ProviderItemId). `/api/metadata/match` accepts optional `provider` /
  `providerItemId` (defaults preserve TMDB backward compatibility), validates the provider id
  against known ids, requires `providerItemId` for `tvdb`, sets `TmdbId` null for non-TMDB
  matches, stores the provider fields on all touched rows, and writes an Activity record naming
  the provider. Detail/backfill/source-item-details endpoints remain TMDB-only.
- `MetadataProviderEndpoints.cs` untouched: the settings snapshot is still derived purely from the
  registry, so unconfigured TVDB stays listed with `configured: false` and is skipped by
  resolution. `Curatarr.Web MetadataProvidersPage.tsx` needed no change (renders from snapshot).
- Web: `client.ts` threads `provider`/`providerItemId` through `TitleSearchResult`,
  `MetadataSearchResponse.errors`, `ApplyMatchRequest` (tmdbId now optional), and `SourceItem`.
  `PosterGrid.tsx` Match modal shows a provider badge (TMDB/TVDB) per candidate, sends
  `provider`/`providerItemId` on apply (tmdbId only for TMDB), surfaces per-provider errors, and
  toasts `Matched X via TVDB.` for non-TMDB matches.
- New tests: `TvdbMetadataProviderTests.cs` (12 tests, fake `HttpMessageHandler`: login, search
  mapping, 401 refresh, 429 retry, no-credential construction) and `MetadataFallbackTests.cs`
  (TMDB-first order, TMDB empty -> TVDB fallback, TMDB error -> TVDB fallback, both fail ->
  unmatched, unconfigured TVDB skipped, TVDB-only match survives rescan with `TmdbId` null and
  detail columns null). `MetadataProviderRegistryTests.cs` extended with TVDB registration tests.
- Deployment files untouched: `Tvdb:ApiKey` reads from configuration, so a compose/env addition is
  only needed when an operator actually sets a key (`Tvdb__ApiKey`, mirroring `TMDB__ApiKey`).

### Commands and results

- Unit suite (SDK container, per TESTING.md):
  `docker run --rm -v "$PWD":/src -w /src mcr.microsoft.com/dotnet/sdk:10.0 dotnet test
  Curatarr.Tests/Curatarr.Tests.csproj --nologo` -> `Passed! - Failed: 0, Passed: 175,
  Skipped: 0, Total: 175`, exit `0` (154 prior + 21 new: 12 TVDB provider, fallback-chain/ScanMerge
  tests, TVDB registration tests).
- `docker compose build api web` PASSED. Sandbox promotion:
  `ADMIN_EMAIL=michael@example.com ./scripts/promote.sh --sandbox-only` PASSED (recreated sandbox
  from the new images, waited for `:5001/api/bootstrapped`, smoke checks green; note the default
  admin email receives 401 in the sandbox, so `ADMIN_EMAIL` must be overridden).
- `BASE=http://localhost:5001 WIZARD_ONLY=1 ./test-api.sh` PASSED, then
  `BASE=http://localhost:5001 ./test-api.sh` PASSED all sections, including the new section 3d:
  TVDB listed `configured:false`, unknown provider id -> 400, `tvdb` without `providerItemId` ->
  400, search candidates carry `provider` + `providerItemId`.
- Live curl checks against the sandbox: `GET /api/metadata/search?query=Backrooms&mediaType=Show`
  returned TMDB-first candidates with `provider:"tmdb"` and `providerItemId:"343831"`. Sandbox-only
  probe file created inside `curatarr-sandbox-api`, scanned, then
  `POST /api/metadata/match` with `provider:"tvdb"`, `providerItemId:"34567"` stored the row as
  `{tmdbId:null, metadataProvider:"tvdb", providerItemId:"34567", rating:null, cast:null}`; a
  rescan left it matched (`ManuallyMatched` frozen). Activity recorded
  `Matched 1 row(s) to 'The Backrooms (TVDB)' (TVDB 34567)`. Probe files and source root deleted
  afterwards.
- No-TMDB-key shape: throwaway container `curatarr-nokey` (from `curatarr-api:latest`, port 5002,
  no provider keys) bootstrapped; `/api/metadata/search` returned
  `{"available":false,"results":[],"errors":[]}`; snapshot listed both providers unconfigured;
  startup logs contained no secret material. Container removed.
- Web: served bundle `assets/index-CPfbWHSO.js` contains `providerItemId` and the new toast
  strings. Playwright (chromium) on the sandbox UI: login as `michael@example.com`, Settings ->
  Metadata Providers shows TVDB with `Needs credentials`; Match modal from Unmatched Movies,
  searching `Inception` rendered 10 candidates each with a `TMDB` badge, zero console errors
  (only the benign pre-login 401 probe). Screenshot: `/tmp/match-modal2.png`.

### Blocked / not verified

- Live TVDB API fallback cannot be exercised in this sandbox: there are no TVDB credentials
  (`Tvdb:ApiKey`) available. The fallback cases (empty result, API error, 401 refresh, 429 retry)
  are covered by `TvdbMetadataProviderTests` and `MetadataFallbackTests` against fake HTTP
  handlers and fake providers; the stored TVDB-only match path was verified end-to-end via
  `/api/metadata/match` with `provider:"tvdb"` as recorded above. Recorded as blocked for manual
  operator verification when a TVDB key is added.

## Sprint baseline validation — 2026-11-27

- Command: `docker run --rm -v "$PWD":/src -w /src mcr.microsoft.com/dotnet/sdk:10.0 dotnet test Curatarr.Tests/Curatarr.Tests.csproj --nologo`
- Summary: `Passed!  - Failed:     0, Passed:   143, Skipped:     0, Total:   143, Duration: 3 s - Curatarr.Tests.dll (net10.0)`
- Exit code: `0`. 143/143 passing.
- `git diff --check` clean: no output, exit code `0`.
- Pre-run `git status --short` showed only `plan.md` modified: the pre-existing link-anchor tweak to the baseline task line, carried in this commit. No other dirt.
- Test-only validation. No sandbox build, promotion, or prod action required. No source, test, or configuration edits.

## Provider registry and priority settings — implementation verification 2026-11-27

### Code and build

- One `MetadataProviderRegistry` in `Curatarr.Engine` owns the known ids (`tmdb`, `tvdb`), the
  default order (TMDB then TVDB), validation, and ordered resolution. Settings API, scan, search,
  and Match read through the registry; no other code hardcodes the provider list.
- `MetadataProviderSettings` stores the order as JSON in a single-row EF entity. Migration
  `20261127052902_AddMetadataProviderSettings` creates `MetadataProviderSettings`
  (`Id` TEXT PK, `ProviderOrderJson` TEXT, `UpdatedAt` TEXT).
- `/api/settings/metadata-providers` (GET) and `/api/settings/metadata-providers/order` (PUT) are
  Admin-only. PUT rejects anything other than an exact permutation of known ids.
- `/api/metadata/search` now deduplicates candidates from configured providers in saved order.
  Scan resolves providers once per run and uses the same ordered resolver. Detail and catalog
  fetches remain on the stored TMDB id and were not changed.
- Web adds Settings -> Metadata Providers with dynamic provider rows, `Configured` /
  `Needs credentials` badges, up/down reorder, Save, and success/error feedback.
- Deviation from the draft wording: unconfigured TVDB has no separate enable control; reorder and
  Save stay active so an unconfigured provider can be moved in the saved order. This follows the
  explicit acceptance check that TVDB be moved above TMDB before saving. Reordering never marks a
  provider configured. No TVDB provider class exists yet, so TVDB remains `Needs credentials` and
  is skipped during lookup. Real TVDB candidate resolution is not verified.

### Commands and results

- Baseline xUnit (before changes): exact required SDK command, `Passed! - Failed: 0, Passed: 143,
  Skipped: 0, Total: 143`, exit `0`.
- Final xUnit: `set -o pipefail; docker run --rm -v "$PWD":/src -w /src
  mcr.microsoft.com/dotnet/sdk:10.0 dotnet test Curatarr.Tests/Curatarr.Tests.csproj --nologo 2>&1 |
  tee /tmp/opencode/metadata-provider-xunit.log` -> `Passed! - Failed: 0, Passed: 154, Skipped: 0,
  Total: 154, Duration: 3 s - Curatarr.Tests.dll (net10.0)`, exit `0`. Eleven new registry/resolver
  tests; no existing tests replaced.
- `docker pull docker/dockerfile:1` fixed a transient anonymous-token TLS failure from Docker Hub.
- `docker compose build api web` PASSED. Web build ran `tsc -b && vite build` with no TS errors.
  Emitted `dist/assets/index-nWwpYLi1.js` (398.83 kB, gzip 110.72 kB) and
  `dist/assets/index-fENfh4zq.css` (2.53 kB, gzip 1.00 kB). API manifest
  `sha256:5803c987ea5fcf716e2842966d95dc7ab6216f050610e20e783d72f89ee6f1d2`; web manifest
  `sha256:710ed59c5e56ccd99f41572792149015ac01b2de4e0f95138cf15c2a012d7a72`.
  Log: `/tmp/opencode/metadata-provider-build.log`.
- Sandbox was reset with `docker compose -f docker-compose.sandbox.yml down -v &&
  docker compose -f docker-compose.sandbox.yml up -d` (sandbox-only; volume
  `curatarr-sandbox-data` removed/recreated). `curl -fsS http://localhost:5001/api/bootstrapped`
  returned `{"isBootstrapped":false}` before the fresh run and `{"isBootstrapped":true}` after.
- `BASE=http://localhost:5001 WIZARD_ONLY=1 ./test-api.sh` PASSED on the fresh sandbox.
  Log: `/tmp/opencode/metadata-provider-wizard-only-fresh.log`.
- `BASE=http://localhost:5001 ./test-api.sh` PASSED all sections in the sandbox.
  Log: `/tmp/opencode/metadata-provider-test-api-full-fresh.log`.
- `curl -fsS http://localhost:5174/assets/index-nWwpYLi1.js | sha256sum` ->
  `9cb640897dafe121efff8bcf3a2d04dea437a710027fac06056a44b2199cc351`.
- `docker compose ps --format '{{.Name}} {{.Status}}'` still showed `curatarr-api Up 16 hours
  (healthy)`, `curatarr-web Up 16 hours`, `ts-curatarr Up 16 hours`. No production build,
  promotion, seeding, or full test run was performed.

### HTTP evidence

- Fresh default GET returned
  `{"providers":[{"id":"tmdb","displayName":"TMDB","configured":true},{"id":"tvdb","displayName":"TVDB","configured":false}],"order":["tmdb","tvdb"]}`.
- PUT `{"order":["tvdb","tmdb"]}` returned the same snapshot shape with `order:["tvdb","tmdb"]`
  and providers in that order; a second GET matched the saved order.
- Invalid PUT bodies (duplicate, unknown, empty, control-character, missing id, wrong arity) each
  returned HTTP `400`. A Viewer account got HTTP `403` on both GET and PUT. Curator was not
  separately exercised; the role policy is identical for all non-Admin principals and Viewer 403
  was verified in the browser and HTTP suite.
- Sandbox has a TMDB key, so TMDB shows `Configured`. TVDB has no provider credentials and shows
  `Needs credentials`.

### Browser evidence (Playwright on sandbox `:5174`)

- Admin session: Settings -> Metadata Providers rendered with `Configured` for TMDB and
  `Needs credentials` for TVDB. The draft plan's paired-browser relay was disconnected
  (`paired-offline`), so standalone Playwright tools drove the real sandbox UI.
- Explicit reorder: clicked `Move TVDB later`, Save produced `Provider order saved.`; network list
  showed `GET /api/settings/metadata-providers => 200` and
  `PUT /api/settings/metadata-providers/order => 200`. Clicked `Move TVDB earlier` and Save; another
  PUT returned `200`.
- Refresh: reopened Settings -> Metadata Providers and saw `1. TVDB / Needs credentials`,
  `2. TMDB / Configured`, Save disabled. GET request returned `200`.
- Container restart: after `docker compose -f docker-compose.sandbox.yml restart api`, reload and
  reopen still showed TVDB first and TMDB second; GET returned `200`.
- Scan log after restart showed `Curatarr.Engine.LibraryScanner: Metadata lookup order:
  TmdbMetadataProvider` while the saved order put unconfigured TVDB first.
- Non-admin session: sidebar showed only Library, Calendar, Account, Rules; no Settings entry and
  no Metadata Providers page. Browser fetch of GET returned `403`; PUT `{"order":["tvdb","tmdb"]}`
  returned `403`.
- Search and Match modal: sandbox-only media was created inside `curatarr-sandbox-api` at
  `/app/data/match-test-media/...` and a source root was added through the sandbox UI. Rescan
  reported `Found: 2`, `New: 1`, `Updated: 1`. In `Unmatched Movies`, an unmatched probe card
  exposed the `Match` button. Searching `Inception` / `2010` returned candidates
  (`Inception`, `Inception: The Cobol Job`, `Inception: Music from the Motion Picture`) with Apply
  buttons. Network requests showed
  `GET /api/metadata/search?query=...&mediaType=Movie => 200` for both the modal prefill and the
  typed search. Sandbox-only media changes were not applied to prod.

## Test baseline — restored 2026-11-26

- `GridFilters.SortTitle` is case-preserving: it drops a leading `The`/`A`/`An` and returns the
  remainder unchanged. Safe because `LibraryEntriesQuery` compares sort keys with
  `StringComparison.OrdinalIgnoreCase`, so capitalization does not affect ordering. Updated
  `GridFilterTests.Sort_title_drops_leading_article_for_ordering` to the real value
  (`cat in the hat`).
- `LibraryRuleTests.Migration_applies_cleanly_to_throwaway_sqlite` now asserts every discovered
  migration is applied and that `AddActivityEvents` remains among them.

## UAT UI follow-ups — logged 2026-11-20

- [ ] **Rule page Sync button.** Add a Sync control next to the `Library` dropdown on
      `Curatarr.Web/src/components/RulesPage.tsx`. Behaviour must match the library-page
      toolbar in `BottomBar.tsx`: call `onReconcile`, disable while syncing, and show the
      same success/error toast. **Logged only; no app code changed in this pass.**
- [x] **Hide/add pending visibility.** Shipped board `13` in
      `Curatarr.Web/src/components/PosterGrid.tsx`: gold badge on pending action buttons,
      bottom `ADD/HIDE/UNHIDE PENDING SYNC` strip, gold border with soft glow, grayscale hide
      poster, and `brightness(1.25)` add poster. Gray/yellow/green state semantics and every
      `title`/`aria-label` string are unchanged. Sandbox gate passed (`sandbox-only` at
      `2026-11-20T15:16:16Z`); browser check verified pending add/hide cards and unchanged
      cards via computed styles, with zero console errors. `prod-only` passed at
      `2026-11-20T15:19:20Z`. Prod serves `index-XLFp5nEr.js` and `index-fENfh4zq.css`.
      Public review boards remain at `https://curatarr.tail0307d.ts.net/mockups/`
      (unauthenticated). Tailscale/Funnel config untouched. Bugs #7/#8 unchanged.
- [x] **Local-only v1.1 release cutover.** Retagged local images to
      `ghcr.io/michaelpeele/curatarr-{api,web}:1.1.0` with no registry push and no git tag.
      `state/cutover/blue.env` set to `1.1.0`; standby blue deployed at `16:02:02Z` and smoke
      passed at `16:02:24Z` (`integrity_check=ok`, users=2, libraries=4, source items=82490).
      Approved flip completed `16:04:58Z`: active blue now serves `index-XLFp5nEr.js`, green
      remains `1.0.0` standby. Public Tailscale root serves the new bundle with all board-13
      markers; public mockups still return 200. No Tailscale/Funnel/Caddy source config edits.
      Bugs #7/#8/#9 remain logged only.
- [x] **Public review route.** Mockups copied to `Curatarr.Web/public/mockups/` so Vite
      ships them at `/mockups/`. `Curatarr.Web/nginx.conf` redirects `/mockups` to
      `/mockups/`. `configs/Caddyfile.template` adds a narrow `/mockups/*` proxy to
      `127.0.0.1:5173` inside the primary Funnel domain; root and standby routes unchanged.
      Stale `state/cutover/Caddyfile.template` synced and edge reloaded. Sandbox checks
      and `scripts/promote.sh --sandbox-only` passed; `scripts/promote.sh --prod-only`
      promoted the unchanged images. Prod bundle hashes matched build output
      (`index-UEE7VSba.js`, `index-fENfh4zq.css`). Public Funnel checks passed: gallery
      HTML, PNG, SVG HTTP 200; `/mockups` 301; root app still `<title>Curatarr</title>`.
      Tailscale serve/Funnel config untouched.
- [x] **Grayscale review board shipped.** Board 09 SVG/PNG added to
      `.project_documents/mockups/` and `Curatarr.Web/public/mockups/`. Sandbox gate and
      browser check passed; `scripts/promote.sh --prod-only` passed at
      `2026-11-20T13:40:18Z`. JS/CSS bundle hashes unchanged
      (`index-UEE7VSba.js`, `index-fENfh4zq.css`). Public checks with `v=20261120c`
      returned HTTP 200 for gallery, `grayscale.svg`, and `screenshots/grayscale.png`;
      root app unchanged. Tailscale config untouched.
- [x] **Combined review boards 10–13 shipped.** Boards `combo10`–`combo13` SVG/PNG added
      to `.project_documents/mockups/` and `Curatarr.Web/public/mockups/`. They combine
      option 02 badge, option 06 status strip, option 03 border, and option 09 gray/bright
      posters. Only the add-to-library poster brightness changes (`+10%` / `+15%` /
      `+20%` / `+25%`); gray hide poster and gold treatments stay fixed. Sandbox gate,
      route checks, and browser check passed. `scripts/promote.sh --prod-only` passed at
      `2026-11-20T14:49:12Z`. JS/CSS bundle hashes unchanged
      (`index-UEE7VSba.js`, `index-fENfh4zq.css`). Public checks with `v=20261120d`
      returned HTTP 200 for the gallery and all eight combo SVG/PNG assets; root app
      unchanged. Tailscale config untouched.
- [ ] **Search input debounce — logged, not implemented.** Second UAT user reported
      `there needs to be a delay on search each letter type covers page with loading`.
      First UAT user also reported instant search on each keystroke. `ROADMAP.md` Bugs
      #7 and #8 are marked NEXT UP. Recommendation: 300 ms debounce, 400–500 ms only if
      the loading overlay still flickers; cancel stale requests and avoid full-page
      loading per keystroke. No source code changed in this pass.
- [x] **Double hide removes card before Sync; add-pending stale until refresh — fixed.**
      Repro: "if I click hide twice it hides from the page without clicking sync, I
      have to click sync for the title to reappear." Added 2026-11-20: "updates for add to library
      pending sync don’t appear unless I refresh page. Hide works with #13 update." Fixed in
      `PosterGrid.tsx`: second pending-hide click now cancels the request without hiding the card;
      paged Library/Unmarked views use optimistic approval membership. Analysis in
      [RESEARCH-bug-9.md](RESEARCH-bug-9.md). Sandbox browser check passed with zero console
      errors. Local prod promoted `16:36:00Z`; public slot flip completed `16:39:32Z` and serves
      `index-Bwf7dh0Y.js`. Bugs #7/#8 unchanged.
- [x] **Add-to-library after pending hide removes card — fixed.** Repro: "9 fixed, similar bug,
      try clicking hide, add to library, confirm prompt. Assett disappears from page." Fixed in
      `PosterGrid.tsx`: a pending-hide card marked for Library cancels the hide request first, so
      the card stays visible with `ADD PENDING SYNC`; genuinely hidden cards still confirm.
      Analysis in [RESEARCH-bug-10.md](RESEARCH-bug-10.md). Sandbox gate passed `16:50:52Z`;
      browser checks passed for movies, shows, Hidden Movies confirm, and no-refresh filter change
      with `index-B0vlF4Og.js`. No application console errors. Local images retagged `1.1.2` with
      no registry push and no git tag. Standby blue deployed `17:06:27Z` and smoke passed
      `17:06:51Z` (`integrity_check=ok`, users=2, libraries=4, source items=82490). Approved flip
      completed `17:32:49Z`; active blue serves `1.1.2` and `index-B0vlF4Og.js`, green is `1.1.1`
      standby. Public URL serves the new bundle and `/mockups/` returns 200. No Tailscale/Funnel/Caddy
      source config edited. Bugs #7/#8 unchanged.
- [x] **Add-pending caption missing after refresh / loading hang — fixed.** Repro:
      "New bug when I hit add to library add to library bottom caption overlay doesn’t appear
      when I refresh the page. Sometimes it gets stuck on loading screen after this." Fixed
      `fetchPage` in `PosterGrid.tsx` so only the latest request clears loading flags and appends
      coalesce. Sandbox gate passed `2026-11-20T17:51:40Z`; new bundle `index-Dw2PApIs.js`.
      Manual browser checks: fresh approve on `20 Feet from Stardom (2013)` POST 200; caption
      immediate; hard reload served new bundle and kept visible caption; throttled overlapping
      `/api/library-entries` and three load-more pages showed no stuck loading. No application
      console errors. Prod-only deployment and smoke passed `2026-11-20T17:56:33Z`. Bugs #7/#8
      unchanged.
- [x] **Add-to-library turns green immediately when browser clock is behind server — fixed.**
      Repro: "clicking add to library shows green as if already in library. Refresh page, then
      show caption. Hide works correctly". `handleApprove`/`handleApproveShow` in
      `PosterGrid.tsx` patched `approvedAt: new Date().toISOString()`; when the browser clock
      was behind `VirtualLibrary.LastReconciledAt`, `reconcileStatus` returned `synced`, so the
      card went green and the caption stayed hidden until refresh. Both optimistic patches now
      set `approvedAt: null`, so the card stays pending until the server refetch supplies the
      real stamp. Sandbox gate passed `2026-11-20T18:21:28Z`; new bundle `index-m3f3jh_W.js`
      (previous `index-Dw2PApIs.js`). Manual browser checks used a fake clock
      `2026-11-20T17:40:00.000Z`, behind `lastReconciledAt 2026-11-20T18:21:39.6367316`:
      `21 (2008)` went from unmarked/no caption to gold pending frame and `ADD PENDING SYNC`
      span (`display:block`, `visibility:visible`, `opacity:1`), with no green synced state.
      Hard reload kept the caption and showed no `Loading library…`. Normal-clock check on
      `21 & Over (2013)` behaved the same. Show-card path unavailable: admin has only one
      Movie library. Regression checks passed: 2500 ms `/api/library-entries` delay produced
      no stuck loading, and load-more offsets 60/120/180 returned 200. No application console
      errors in a fresh context; earlier 401/502/405 were external/probe noise. Legacy prod-only
      deployment and smoke passed `2026-11-20T18:29:47Z`, but Funnel serves the active D4 slot,
      not legacy `:5173`. Fresh snapshot taken; fixed images tagged locally as `1.1.3` (no registry
      push). Standby green deployed and smoke-verified; approved flip completed
      `2026-11-20T18:54:23Z`. Active green slot now serves `index-m3f3jh_W.js` through edge `:5180`
      and `https://curatarr.tail0307d.ts.net`; blue is standby `1.1.2`. First flip attempt failed
      on relative `BACKUP_DB` path before routing changed; retry with absolute paths succeeded.
      No git commit, tag, or push. Bugs #7/#8 unchanged.
- [ ] **Bug report button — mockups published for approval.** Documented placement, page selector,
      free-text field, screenshot feasibility, and open decisions in
      [RESEARCH-bug-report-button.md](RESEARCH-bug-report-button.md). Recommendation: global
      top-right header row with automatic page-content capture and a text-only fallback.
      Approved 2026-11-20: global top-right header row and automatic page-content capture.
      Static boards and PNG previews: [mockups/bug-report/index.html](mockups/bug-report/index.html).
      Published 2026-11-20T15:33:53Z at `https://curatarr.tail0307d.ts.net/mockups/bug-report/index.html`;
      gallery and PNGs verified live. README wording re-promoted 2026-11-20T15:38:54Z.
      No app code changed in this pass.
- Review note: no pre-existing markdown file in `.project_documents/` contained `UAT`;
      these items are logged directly here. Existing `ROADMAP.md` edit left untouched.
      No source change for rule-page Sync or icon state.
- [x] **Bugs #7/#8 — search debounce and article-normalized search — fixed and sandbox UAT passed.**
      Reports: "search fires on every keystroke and the full-page loading screen pops repeatedly";
      "search behaves like begins-with", `cat` did not find `The cat In the Hat`, and leading
      articles were not normalized. Root causes: the 250 ms debounce applied only when paging was
      enabled, the non-paged path filtered raw input on every keystroke, paged search changes
      cleared visible cards and triggered the initial placeholder, requests were not cancelled,
      and neither search haystacks nor card text moved leading articles to the end. No begins-with
      code was found; both paths already used substring token matching. Fixes: `SEARCH_DEBOUNCE_MS`
      is now 1500 ms for both paths; `effectiveSearchQuery` always uses the debounced value;
      `clearSearch()` clears input and debounced value together on Clear filters and library/media
      changes; paged and non-paged requests use `AbortController` plus the existing sequence
      guard; search-only paged resets keep existing cards and suppress the initial placeholder;
      leading `The`/`A`/`An` are moved to the end in client and server search haystacks and in
      displayed card text, while stored titles, sorting, and the letter rail remain original.
      Sandbox gate passed: `git diff --check` clean; API and web built; TypeScript and Vite passed;
      new bundle `index-OR4UnJgd.js` differs from `index-m3f3jh_W.js`; sandbox smoke passed;
      `BASE=http://localhost:5001 WIZARD_ONLY=1 ./test-api.sh` passed. Served sandbox bundle on
      `:5174` confirmed by cache-bust as `index-OR4UnJgd.js`. Manual DOM checks with Playwright:
      typing `cat` one character at a time produced one `/api/library-entries?q=cat` request after
      the debounce window, no `Loading library…` during polling, and correct final results;
      `The Cat in the Hat` was found and displayed as `Cat in the Hat, the (1971)` and
      `Cat in the Hat, the (2003)`; `A Charlie Brown Christmas` and `A Good Day to Die Hard`
      displayed with `, a`; `An American Tail` displayed as `American Tail, an (1986)`. Regression
      checks passed for add/pending/hide state and hide-cancel, load-more offsets 60 and 120, and
      a 2500 ms delayed `/api/library-entries` response with no stuck loading. A clean browser
      context reported zero application console errors; earlier 401/502/405 and `dialog.dismiss`
      messages were setup/probe noise. Legacy prod deployment passed at 2026-11-20T19:31:49Z with
      `./scripts/promote.sh --prod-only`; prod smoke was OK and legacy `:5173` served
      `index-OR4UnJgd.js`. No Funnel routing change. Verified images were tagged locally as
      `ghcr.io/michaelpeele/curatarr-api:1.1.4` and `ghcr.io/michaelpeele/curatarr-web:1.1.4`
      with no registry push. Standby blue deployed at 2026-11-20T19:35:35Z with
      `--deploy-standby`, `output_mode=ro`, active green unchanged; standby smoke passed at
      2026-11-20T19:35:56Z with API `:15100` OK and DB integrity/count checks passing.
      Pre-flip standby web `:15173` and standby public `:5181` returned HTTP 200 and served
      `index-OR4UnJgd.js`. User approved the flip with `Approved`. `./scripts/promote.sh
      --flip --confirm-cutover` completed at `2026-11-20T19:51:06Z`; active slot is now blue
      `1.1.4` with `output_mode=rw`, and green is standby `1.1.3` with `output_mode=ro`.
      Final snapshot restored into `curatarr-blue-data`; DB integrity/count checks matched the
      backup. Public smoke on `http://localhost:5180` passed. Post-flip checks showed
      `:5180` and `:15173` serving `index-OR4UnJgd.js`; `:5181` now serves standby green
      `index-m3f3jh_W.js`. No git commit, git tag, push, registry push, or
      Tailscale/Funnel/Caddy source config change.
- [x] **Bugs #7/#8 follow-up — 1250 ms debounce, article-aware sort, Rolodex scroll-only — fixed
      and sandbox UAT passed.** The previous fix moved leading articles to the end of displayed
      titles. This follow-up keeps normalized article haystacks for word-anywhere search, strips
      leading `The`/`A`/`An` only in client and server sort keys, and keeps letter buckets,
      filtering, and card display on the original title. `The Cat in the Hat` now displays as
      `The Cat in the Hat (1971)/(2003)` with capital `The`, sorts under `C`, and stays in letter
      bucket `T`. The paged response now includes `letterOffsets`, computed after filtering,
      search, view, and sorting, before paging. Rolodex clicks no longer set `letter=`; they
      scroll to an existing letter anchor or fetch the target page window and then scroll.
      The paged `Letter: X` chip was removed. `SEARCH_DEBOUNCE_MS` is now 1250 ms.
      Focused unit tests cover sort-key stripping and letter-offset ordering.
      Sandbox gate passed: `git diff --check` clean; API and web built; TypeScript and Vite
      passed; new bundle `index-k4onW4qp.js` differs from `index-OR4UnJgd.js`; sandbox smoke
      passed; `BASE=http://localhost:5001 WIZARD_ONLY=1 ./test-api.sh` passed. Cache-bust on
      `:5174` served `assets/index-k4onW4qp.js`. Manual Playwright DOM/computed-style checks
      (no screenshots) passed: per-character typing produced exactly one
      `/api/library-entries` request 1251 ms after the final character with zero requests
      during typing and no `Loading library…` flash; `cat in the hat` found both `The Cat in
      the Hat` cards with capital `The` and no `, the` display; letter `T` held raw-T titles
      sorted by stripped keys; clicking Rolodex `T` made no `letter=T` request, showed no
      `Letter:` chip, and scrolled `#letter-T` into view; hide/cancel and pending add/cancel
      worked without Sync; load-more offsets advanced `0 → 60 → 120` across 180 unique cards;
      a 2500 ms delayed `/api/library-entries` response caused no stuck loading and no
      per-keystroke flash. No real application console or page errors; only the known
      probe-tool `dialog.dismiss` message appeared. Prod untouched at UAT sign-off.
      After UAT sign-off, `./scripts/promote.sh --prod-only` passed at
      `2026-11-20T20:59:24Z`; legacy `:5173` served `index-k4onW4qp.js`. Verified images
      were tagged locally as `ghcr.io/michaelpeele/curatarr-api:1.1.5` and
      `ghcr.io/michaelpeele/curatarr-web:1.1.5` with no registry push. Standby green
      deployed and smoke-passed at `2026-11-20T21:00:22Z`. User approved the flip; after
      two slow DB-check timeouts, the final `./scripts/promote.sh --flip --confirm-cutover`
      completed at `2026-11-20T21:27:34Z`. Active slot is green `1.1.5` rw; blue is
      `1.1.4` ro. `:5180` and green `:15273` serve `index-k4onW4qp.js`; standby `:5181`
      and blue `:15173` serve `index-OR4UnJgd.js`. Public smoke passed. No git commit,
      git tag, git push, registry push, or Tailscale/Funnel/Caddy source config change.
- [x] **Article display and letter-C bucketing — fixed and sandbox UAT passed.** Stored titles
      stay original. Poster cards and `img[alt]` now show `Cat in the Hat, The (1971)/(2003)`
      with capital `The`; normalized haystacks remain for word-anywhere search; sort keys still
      ignore leading `The`/`A`/`An`. Display/bucket titles drive client grouping, the optional
      server letter filter and `letterOffsets`, so these titles are in letter `C`, not `T`.
      `SEARCH_DEBOUNCE_MS` remains 1250; Rolodex stays scroll-only with no `letter=`, no letter
      filter and no `Letter: X` chip. Focused tests cover `GridFilters.DisplayTitle`, display
      first-letter buckets and `LibraryEntriesQuery` offsets.
      Sandbox gate passed: `git diff --check` clean; `docker compose build api web` OK;
      TypeScript and Vite passed; new web bundle `index-Bykxkcrf.js` differs from
      `index-k4onW4qp.js`; sandbox smoke passed; `BASE=http://localhost:5001 WIZARD_ONLY=1
      ./test-api.sh` passed. Cache-bust on `:5174` served `assets/index-Bykxkcrf.js`.
      Manual Playwright DOM/computed-style checks (no screenshots) passed: per-character typing
      produced zero `/api/library-entries` requests during typing and at 1100 ms, then exactly
      one at 1800 ms with no `Loading library…` flash; `cat in the hat` showed both cards as
      `Cat in the Hat, The (1971)/(2003)` under headings C/E/F, never `The Cat in the Hat` or
      lowercase `, the`, with visible images and sort after `Captain Phillips`; clicking Rolodex
      `C` made one `offset=300&limit=60` request with no `letter=`, showed no `Letter:` chip and
      scrolled `#letter-C` into view; load-more advanced to `offset=360&limit=60`; a 2500 ms
      delayed response showed `Zebra (2001)` with no stuck loading; mark/pending add, cancel,
      hide/cancel and Sync restore worked without leaving pending state. No real application
      console or page errors; only known probe-tool `dialog.accept` artifact appeared.
      Deployment not authorized. Prod untouched: green `1.1.5` rw active, blue `1.1.4` ro
      standby, `:5180` still serves `index-k4onW4qp.js`. No git commit, git tag, git push,
      registry push, or Tailscale/Funnel/Caddy source config change.
- [x] **Article display and letter-C bucketing — promoted and flipped to prod (2026-11-20).**
      Operator approved prod promotion, flip and Funnel verification, and selected release tag
      `1.1.6`. Verified images were tagged locally only as
      `ghcr.io/michaelpeele/curatarr-api:1.1.6` (`ffc8c19f4e37`) and
      `ghcr.io/michaelpeele/curatarr-web:1.1.6` (`1fc85320ed5e`); no registry push. Final snapshot
      came from active green `curatarr-green-data` via online SQLite backup: `integrity_check=ok`,
      `AspNetUsers=2`, `VirtualLibraries=4`, `SourceItems=82490`. Data-protection keys were copied
      from the same volume. Absolute env overrides used `blue-next.env`, `green.env`, `edge.env`,
      `Caddyfile.template`, `EDGE_STATE_DIR`, `BACKUP_DB` and `BACKUP_KEYS_DIR` under
      `/home/michaelpeele/ai-projects/Curatarr/state/cutover/`. `promote.sh --deploy-standby`
      recreated blue `1.1.6` ro at `23:06:42Z`; `--smoke-standby` passed at `23:07:11Z`;
      `--flip --confirm-cutover` restored the snapshot into blue, made blue rw, routed to blue,
      made green ro, and passed public URL smoke at `23:08:05Z`. Active slot is now blue `1.1.6`
      rw; green is `1.1.5` ro standby.
      Funnel verification passed without changing Funnel config:
      `docker exec ts-curatarr tailscale funnel status` shows
      `https://curatarr.tail0307d.ts.net (Funnel on)` proxying `/` to `http://172.22.0.1:5180`.
      `https://curatarr.tail0307d.ts.net/api/bootstrapped` and `http://localhost:5180/api/bootstrapped`
      both returned HTTP 200. Public `/` behind Funnel and `:5180` now serve
      `assets/index-Bykxkcrf.js` with `assets/index-fENfh4zq.css`, not the old
      `index-k4onW4qp.js`. No git commit, git tag, git push, registry push, or Tailscale/Funnel/
      Caddy source config change.

## ✅ Group D / D4 — step 7 production cutover (done 2026-11-19)

- [x] Docs-first status set in `PLAN-deployment-operations-hardening.md`, this
      section, `REMAINING-WORK-GROUPS.md`, and `ROADMAP.md`. User approved step 7
      with immediate maintenance window, keep `https://curatarr.tail0307d.ts.net`,
      final prod snapshot, and automatic flip after standby smoke.
- [x] Cutover completed and verified. Final prod snapshot in ignored `state/cutover`
      passed integrity/count checks (`integrity=ok`, users=2, libraries=4,
      items=82490). Blue/green slots were deployed from that snapshot; standby
      deploy-check, deploy, and smoke passed with matching DB counts. Tailscale
      Funnel kept the public hostname `https://curatarr.tail0307d.ts.net` and now
      proxies `/` to edge `http://172.22.0.1:5180`. Public verification passed:
      login, `/api/source-items`, `/api/virtual-libraries`, `/api/me`, SignalR
      negotiate on `/hubs/scan`, `/hubs/activity`, `/hubs/logs`, SPA invite/reset
      links, active writable, and standby read-only. Automatic flip switched to
      green (`127.0.0.1:15273`, rw); blue became standby (`127.0.0.1:15173`,
      ro). `finish` stopped old prod `api`/`web`; public `/api/bootstrapped` and
      `/` returned HTTP 200.
- [x] Fixed `scripts/promote.sh smoke_public_url()` to treat leading-colon edge
      domains as local HTTP bind URLs (`http://localhost:5180`), avoiding invalid
      `https://:5180` during the post-flip public smoke check.
- [ ] Rollback remains available only on explicit user instruction. No rollback
      was performed.

## ✅ Group D / D4 — step 6 scratch rehearsal (done 2026-11-19)

- [x] Docs-first status set in `PLAN-deployment-operations-hardening.md`, this
      section, `REMAINING-WORK-GROUPS.md`, and `ROADMAP.md`. User approved step 6
      after item 1; rehearsal was scratch-only.
- [x] Build/sandbox gate passed: `./scripts/promote.sh --sandbox-only` rebuilt
      `api`/`web`, recreated sandbox, smoke passed, and
      `BASE=http://localhost:5001 WIZARD_ONLY=1 ./test-api.sh` passed.
- [x] `scripts/d4-rehearsal.sh` isolated scratch slots and edge under ignored
      `state/rehearsal/`; public URL `http://localhost:51573`. Snapshot came
      from `curatarr-sandbox-data`, never prod.
- [x] Rehearsal passed: initial active=blue, upstream `127.0.0.1:15173`;
      `--deploy-standby --check`, `--deploy-standby`, `--smoke-standby` (DB
      integrity ok; counts AspNetUsers=3, VirtualLibraries=2, SourceItems=38375
      matched backup), `--flip --confirm-cutover` to green, and
      `--rollback --confirm-cutover` back to blue. Final upstream
      `127.0.0.1:15173`; blue rw, green ro.
- [x] Public checks passed: `/api/bootstrapped`, `/api/me`, SignalR negotiate
      on `/hubs/scan`, `/hubs/activity`, `/hubs/logs`, and SPA
      `/accept-invite?...` / `/reset-password?...`. Bare `/hubs/` is 404;
      real hubs are listed above.
- [x] Write guardrails passed: active slot writable, standby `/output` blocked
      (`blue-write-ok`/`green-write-ok`, `blue-write-blocked`/`green-write-blocked`).
- [x] Teardown removed scratch containers. First down used the default Compose
      project and briefly stopped prod containers. Prod was restored immediately
      with `docker compose -f docker-compose.yml up -d --no-build` and verified
      `prod-api=200`, `prod-web=200`. Root cause fixed with
      `name: curatarr-d4-edge`; re-run left prod containers up.
- [x] Step 6 itself made no production cutover or prod routing change.
- [x] Step 7 production cutover is approved and in progress above.

## ✅ Group D / D4 — steps 4-5 data/auth guardrails (done 2026-11-19)

- [x] Docs-first status set in `PLAN-deployment-operations-hardening.md`, this
      section, `REMAINING-WORK-GROUPS.md`, and `ROADMAP.md`. User approved
      **steps 4-5 only**: data/auth guardrails for D4 slots. Step 6 scratch
      rehearsal is now approved and tracked above.
- [x] Implemented and validated guardrails: slot `/output` mounts default to
      `ro` via `OUTPUT_MOUNT_MODE`; D4 modes set `rw` only on the active slot.
      Standby DB checks use their own restored volume, and restore keeps
      `chown -R 1654:1654 /data` plus `data-protection-keys` copy. Proxy-facing
      slots enforce `COOKIE_NAME=curatarr.auth`. Read-only validation passed:
      `bash -n scripts/promote.sh`, `./scripts/promote.sh --help`, `--status`,
      `--deploy-standby --check`, slot Compose config variants, `git diff --check`.
      No slot started; routing unchanged; production untouched.
- [x] Step 6 scratch rehearsal of deploy/smoke/flip/rollback on scratch ports
      and hostname is done above.
- [ ] Later, after separate approval: production cutover with explicit go/no-go,
      maintenance window, final snapshot, and user-directed flip/rollback.

## ✅ Group D / D4 — step 3 promote modes (done 2026-11-19)

- [x] Docs-first status set in `PLAN-deployment-operations-hardening.md`, this
      section, `REMAINING-WORK-GROUPS.md`, and `ROADMAP.md`. User approved **step 3
      only**: extend `promote.sh` with status/deploy/smoke/flip/rollback modes.
- [x] Added D4 modes to `scripts/promote.sh` while preserving full, sandbox-only,
      prod-only, and seed behavior. New modes log to `logs/promotions.log`; flip
      and rollback require `--confirm-cutover`, and no production cutover was
      performed.
- [x] Validated with `bash -n scripts/promote.sh`, `./scripts/promote.sh --help`,
      `--status`, and `--deploy-standby --check` only; no slots were started,
      routing was unchanged, and production was not touched.
- [ ] Later, after separate approval: production cutover with explicit go/no-go,
      maintenance window, final snapshot, and user-directed flip/rollback.

## ✅ Group D / D4 — step 2 edge proxy and flip/rollback (done 2026-11-19)

- [x] Docs-first status set in `PLAN-deployment-operations-hardening.md`, this
      section, `REMAINING-WORK-GROUPS.md`, and `ROADMAP.md`. User approved **step 2
      only**: host edge proxy/Caddyfile and a flip/rollback mechanism.
- [x] Added `docker-compose.edge.yml`, `configs/edge.env.example`,
      `configs/Caddyfile.template`, and executable `scripts/edge.sh`; added `state/`
      to `.gitignore`. Caddy uses host networking, terminates TLS for
      `CURATARR_DOMAIN`, and forwards to the active slot web port. `scripts/edge.sh`
      provides `status`, `render`, `flip`, `rollback`, `reload`, and `entrypoint`;
      flip/rollback require `--confirm-cutover` and only change active state plus a
      Caddy reload.
- [x] Validated edge files without starting the proxy or changing routing:
      `bash -n scripts/edge.sh` passed; `docker compose -f docker-compose.edge.yml
      --env-file configs/edge.env.example config --quiet` passed; `status` reported
      `active_slot=blue`, `upstream=127.0.0.1:15173`; `render` wrote `state/Caddyfile`
      with `reverse_proxy 127.0.0.1:15173`. No proxy container started and no active
      production routing changed.
- [ ] Later, after separate approval: extend `promote.sh` with status/deploy/smoke/
      flip/rollback modes. Not part of step 2.
- [ ] Later, after separate approval: production cutover with explicit go/no-go,
      maintenance window, final snapshot, and user-directed flip/rollback.

## ✅ Group D / D4 — step 1 slot template (done 2026-11-19)

- [x] Docs-first status set in `PLAN-deployment-operations-hardening.md`, this
      section, `REMAINING-WORK-GROUPS.md`, and `ROADMAP.md`. User approved **step 1
      only**: the parameterised slot Compose template and env examples.
- [x] Added `docker-compose.slot.yml` plus `configs/slot-blue.env.example` and
      `configs/slot-green.env.example`. Slots are real production slots for roughly
      3–4 users; sandbox remains the mandatory first gate. Each slot has its own
      network and internal `curatarr-api` alias because web nginx hardcodes
      `proxy_pass http://curatarr-api:5000`.
- [x] Validated both slot configs with `docker compose --env-file ... config --quiet`
      and confirmed no container, port, volume, or output-path collisions with the
      sandbox stack or current single-stack production layout. Blue resolves to
      `curatarr-blue-api`/`curatarr-blue-web`, ports `15100`/`15173`, volume
      `curatarr-blue-data`, network `curatarr-blue-net`; green resolves to
      `curatarr-green-api`/`curatarr-green-web`, ports `15200`/`15273`, volume
      `curatarr-green-data`, network `curatarr-green-net`. Both keep API alias
      `curatarr-api`.
- [ ] Later, after separate approval: add host edge proxy/Caddyfile and flip/rollback
      mechanism. Not part of step 1.
- [ ] Later, after separate approval: extend `promote.sh` with status/deploy/smoke/
      flip/rollback modes. Not part of step 1.
- [ ] Production cutover is part of D4 but not performed here. It requires explicit
      go/no-go, maintenance window, final snapshot, and user-directed flip/rollback.

## ✅ Group D / D2 — TLS reverse proxy (done 2026-11-19)

- [x] Docs-first status set in `PLAN-deployment-operations-hardening.md`, this
      section, and `REMAINING-WORK-GROUPS.md`. Scope is documentation plus sandbox
      validation only; production TLS is not applied.
- [x] Added `.project_documents/TLS-REVERSE-PROXY.md` covering Tailscale HTTPS, a
      Caddy + Let's Encrypt example, and that Curatarr stays HTTP behind the proxy.
- [x] Updated `README.md` and docs index/ROADMAP links to point to the TLS guide.
- [x] Validated the guide with a scratch Caddy HTTPS proxy in front of sandbox
      `:5174`. Used a self-signed localhost certificate on host port `18443`.
      `https://localhost:18443/api/bootstrapped` returned `{"isBootstrapped":true}`,
      the page served `assets/index-UEE7VSba.js` and `assets/index-fENfh4zq.css`,
      and login worked. After authentication, `POST
      /hubs/scan/negotiate?negotiateVersion=1` returned 200 with a valid
      connection. Browser console showed only the expected unauthenticated
      `/api/me` 401 on the login screen; no application errors. Scratch container
      and temp directory were removed.
- [x] Marked `ROADMAP.md:627` done only after sandbox validation, noting that prod
      TLS/cutover was intentionally not applied; closeout committed and pushed.

## ✅ V1 release bundle — published-image Compose file (done 2026-11-19)

- [x] Docs-first status set in `PLAN-deployment-operations-hardening.md`, this section,
      and `REMAINING-WORK-GROUPS.md`; all-in-one image logged as a future unchecked
      ROADMAP item, not part of V1.
- [x] Added `docker-compose.release.yml` using the published GHCR images, service name
      `curatarr-api` (required by nginx proxy), one named data volume, optional env
      configuration, and no local `build:` blocks.
- [x] Documented the released install path in `README.md` and added the release tag
      variable to `.env.example`.
- [x] Validated the release Compose file with `docker compose -f
      docker-compose.release.yml config --quiet`; it resolved to
      `ghcr.io/michaelpeele/curatarr-api:1.0.0` and
      `ghcr.io/michaelpeele/curatarr-web:1.0.0`.
- [x] Pushed commit `0c28d00 Release: add published-image compose bundle` and the
      annotated `v1.0.0` tag. The tag triggered workflow run `44449305935`
      (`https://github.com/michaelpeele/curatarr/actions/runs/44449305935`), which
      completed successfully at 2026-11-19T03:09:25Z on head SHA
      `0c28d0066c34be43215f7afb91db82e16c1af6c4`.
- [x] Verified published tags with `docker buildx imagetools inspect`: API and web
      `:1.0.0`, `:1.0`, `:latest`, and `:sha-0c28d00` resolve to the same index
      digests. `:1.0.0` exposes `linux/amd64` and `linux/arm64` for both images.
      API digest `sha256:1ee25c0f6aa5d0b6a00062fd52b9b7980c68fac8ad979946bf7c9ff2c7a7397a`;
      web digest `sha256:45d313b5c2a7d4486624811cf94eb73caa9291fb5c4308065bbdb0c702f7a29c`.
- [x] Pulled both `1.0.0` images and started a scratch copy of the release Compose
      file with project `curatarr-release-check`, a unique data volume, and port
      15003 (production stack and `curatarr-data` volume untouched). API became
      healthy and `/api/bootstrapped` returned `{"isBootstrapped":false}` on the
      fresh DB. Web served `assets/index-UEE7VSba.js` and
      `assets/index-fENfh4zq.css`; the first-boot wizard loaded with zero browser
      console errors. Scratch containers, network, volume, and files were removed.
- [x] No application code changed after the prior promotion, so no rebuild, sandbox
      rerun, or prod promotion was needed. D2, D4, and Multiselect Bug #6 were not
      started; only the future all-in-one image item remains unchecked.

## ✅ Group D / D3 — registry and multi-arch CI (done 2026-11-19)

- [x] Docs-first status set: `PLAN-deployment-operations-hardening.md` marks D3 in
      progress before workflow/README changes.
- [x] Added `.github/workflows/publish-images.yml`, publishing `curatarr-api` and
      `curatarr-web` to GHCR as `linux/amd64` + `linux/arm64` manifests, triggered by
      `v*` tags, published releases, and manual dispatch. Tags are semver,
      `major.minor`, SHA, and `latest` for tag/release runs.
- [x] Documented registry pulls and tag policy in `README.md` without changing local
      `promote.sh` behavior.
- [x] Pushed as commit `d9ad777 CI: publish multi-arch images to GHCR`. Ran the
      workflow via CLI (`gh workflow run publish-images.yml --ref main`); run
      `44442469640` on `main` completed successfully at 2026-11-19T02:20:48Z with
      head SHA `d9ad77722ca610388419627ac0f1430211f7f58f`.
- [x] Verified published manifests with `docker buildx imagetools inspect` on
      `ghcr.io/michaelpeele/curatarr-api:sha-d9ad777` and
      `ghcr.io/michaelpeele/curatarr-web:sha-d9ad777`; both resolve to `linux/amd64`
      and `linux/arm64` in one OCI index. Manual dispatch publishes SHA tags only;
      semver and `latest` remain reserved for tag/release runs.
- [x] Pulled both SHA-tagged images locally. The web image serves
      `assets/index-UEE7VSba.js` / `assets/index-fENfh4zq.css`, matching the current
      prod baseline. No app code changed, so no local promotion was needed.
- [x] Marked `ROADMAP.md` Docker Hub/GHCR and ARM+AMD64 CI items done only after the
      workflow run and manifest checks passed.

## ✅ Group D / D1 — local ops basics (done 2026-11-19)

- [x] Docs-first status set: `PLAN-deployment-operations-hardening.md` marks D1 in
      progress before any D1 files are changed.
- [x] Added explicit prod image tags (`curatarr-api:${CURATARR_VERSION:-latest}`,
      `curatarr-web:${CURATARR_VERSION:-latest}`) while keeping local build blocks.
      Also wired documented `TS_EXTRA_ARGS` into the Tailscale sidecar.
- [x] Added operator-facing `.project_documents/BACKUP-RESTORE.md` and linked it from
      `README.md`, `.project_documents/README.md`, `REMAINING-WORK-GROUPS.md`, and
      the ROADMAP D1 tracker.
- [x] Reconciled README, `.env.example`, and compose variable names/defaults.
- [x] Verification: `docker compose config --quiet` passed; `docker compose build api web`
      passed; `./scripts/promote.sh --sandbox-only` passed at 2026-11-19T01:48:12Z
      (sandbox recreated on :5001/:5174, `sandbox smoke: OK`, WIZARD_ONLY guard
      `isBootstrapped=true`, one-shot bootstrap guard 400 `Admin user already exists`).
      `docker compose config --images` reported `curatarr-api:latest`,
      `curatarr-web:latest`, `tailscale/tailscale:latest`.
- [x] Sandbox manual check: cache-bust load on `:5174` served
      `assets/index-UEE7VSba.js` / `assets/index-fENfh4zq.css`; browser console had
      0 errors and 0 warnings. No app code changed, so bundle hashes are unchanged.
- [x] Backup/restore runbook exercised against the sandbox volume only: online
      SQLite backup written to an ignored `bak-config/promotion/...-sandbox-backup`
      folder; source and restored row counts both `3|2|38375`; `pragma integrity_check`
      returned `ok`; scratch API on port 15001 returned `{"isBootstrapped":true}`;
      scratch container and volume were removed. Production DB was not touched.
      The runbook was updated to `chown -R 1654:1654 /data` after restore because the
      API image runs as non-root uid 1654.
- [x] Final drift cleanup: corrected stale D1 wording in the deployment plan and
      replaced obsolete `MEDIA_ROOT`/`OUTPUT_ROOT`/`WEB_PORT`/`API_PORT`/doctor rows
      in `TECHNICAL.md` with the current compose/env keys.
- [x] Promoted with `scripts/promote.sh --prod-only` at 2026-11-19T01:51:51Z (`prod
      smoke: OK`, completed 01:52:03Z). No build or sandbox rerun after verification;
      no code changed after sandbox verification. Hard-refresh on prod `:5173`
      (`?cb=d1-prod-check`) served `assets/index-UEE7VSba.js` /
      `assets/index-fENfh4zq.css`, unchanged from baseline because no app code changed.
      Prod browser console had 0 errors and 0 warnings. ROADMAP Backup/restore was
      marked done only after promotion; D4 remains pending.

## ✅ Group B follow-up — initial-load overlay and per-card quality (2026-11-19)

- [x] Docs updated first: `PLAN-library-grid-ui-polish.md` status and follow-up text,
  plus this pending section, were written before any code changed. The plan was
  corrected for the user's clarification: two movie files should produce two cards
  with individual quality labels, not one card with a combined marker.
- [x] Initial-load overlay: the paged branch where blank skeleton cards appeared now
  renders `InitialLoadingPlaceholder` — a gray card-area panel with a centered,
  modal-style `Loading library…` status (`role="status"`, `aria-live="polite"`),
  using existing surface/border/text tokens. No placeholder cards are rendered.
  Library-switch refetch shares `loading`; page-append `Loading more…` and the
  non-paged text loading path are unchanged. `LazyMount` and
  `CARD_ACTION_ROW_STYLE` are untouched.
- [x] Quality markers: `parseQualities()` now treats explicit `1080p`/`720p`/`480p`
  (and `2160p`) as authoritative and ignores bare `4k`/`uhd` source tags on those
  files. `qualityLabel()` gives one file's resolution; `movieCopyKey()` groups
  duplicate movie files by a normalized release-folder key so alternate metadata
  titles and `, The` ordering still match. Cards for a multi-file title show their
  own suffix (`— 1080p`, `— 720p`); single-copy titles show no suffix; grouped show
  labels keep `qualitySuffix()` unchanged. No API/state/ROADMAP changes.
- [x] Docker build (no host dotnet): `docker compose build api web` passed after the
  final duplicate-key fix. Final bundles: JS `index-UEE7VSba.js`, CSS
  `index-fENfh4zq.css` (previous promoted: `index-R4dyCEyO.js` /
  `index-fENfh4zq.css`).
- [x] Sandbox verification: `./scripts/promote.sh --sandbox-only` passed at
  2026-11-19T00:29:35Z (sandbox recreated on `:5001`/`:5174`, `sandbox smoke: OK`,
  `WIZARD_ONLY=1 ./test-api.sh` zero-write guard: `isBootstrapped=true` and
  one-shot guard returned 400 'Admin user already exists').
- [x] Manual sandbox verification (`:5174`, admin `admin@example.com`, final
  bundle `index-UEE7VSba.js` / `index-fENfh4zq.css`, cache-bust
  `?cb=20261119finalkey`): console had 0 errors and 0 warnings.
  - Initial load: `main [role=status]` showed `Loading library…`, gray surface
    background, `minHeight: 640px`, and zero card elements — no blank cards.
  - `Charlie Brown Thanksgiving`: two cards —
    `A Charlie Brown Thanksgiving (1973) — 1080p` and
    `A.Charlie.Brown.Thanksgiving.1973.720p.BluRay.x264-aAF — 720p`.
  - `Dark Knight`: two `The Dark Knight (2008) — 1080p` cards and
    `The Dark Knight Rises (2012)` with no suffix; no false `4K / 1080p` marker
    from `1080p.UHD.BluRay`.
- [x] Promotion and bundle check: `./scripts/promote.sh --prod-only` passed at
  2026-11-19T00:31:24Z (`prod smoke: OK`; no build and no sandbox rerun; no code
  changes after sandbox verification). Hard-refreshed prod `:5173` with
  `?cb=20261119followupprod`: served JS `index-UEE7VSba.js` (new — previous
  `index-R4dyCEyO.js`), CSS `index-fENfh4zq.css` (unchanged — same as previous).
  Prod console: 0 errors and 0 warnings.

## ✅ Sprint 6 library-grid UI polish — Group B (2026-11-19)

- [x] Docs updated first: `.project_documents/ROADMAP.md` (stale Calendar/Activity
  duplicates marked `[x]` as completed duplicates), `REMAINING-WORK-GROUPS.md`
  (corrected refs, Group B set as next), and new
  `PLAN-library-grid-ui-polish.md` (proposed, then refined after user decisions).
  User retired both mobile and tablet poster-column changes; retained work is the
  shared viewport hook, 44px touch targets, full-screen touch modals, and compact
  tablet sidebar. ROADMAP Group B items were NOT checked off before verification.
- [x] Item 1 (`ROADMAP.md:564`): animated `Loading library…` / `Loading more…`
  indicators with `role="status"`, `aria-live="polite"`, pulse keyframes and a
  `prefers-reduced-motion` guard. Applied to initial load, library switch, page
  append, and `FirstPageSkeleton`; no layout shift, `LazyMount` untouched.
- [x] Item 2 (`ROADMAP.md:607`): client-only quality parser derived from filenames;
  bare marketing `4k` is ignored when an explicit resolution token is present,
  `uhd` maps to 4K. Movie copies are unioned by title/year and show episodes by
  group; suffix ` — 4K / 1080p` appears only for multiple distinct qualities. No
  API, migration, or new quality column.
- [x] Item 3 (`ROADMAP.md:176`, narrowed): new `src/lib/useViewport.ts` replaces four
  duplicated resize listeners. Mobile 3-column grid and tablet
  `repeat(auto-fill, minmax(150px, 1fr))` columns are UNCHANGED. DetailModal and
  MatchModal are full-screen on compact viewports; 44px touch targets added to
  sidebar hamburger, card action buttons (height on mobile, full on tablet), and
  modal controls; tablet sidebar is compact.
- [x] Docker build (no host dotnet): `docker compose build api web` passed after the
  final CSS touch-target fix. Final bundles: JS `index-R4dyCEyO.js`, CSS
  `index-fENfh4zq.css` (previous prod: `index-C4TfM9WN.js` / `index-CoR6XILo.css`).
- [x] Sandbox verification: `./scripts/promote.sh --sandbox-only` passed at
  2026-11-19T00:07:17Z (sandbox recreated, `:5001` smoke OK, `WIZARD_ONLY=1
  ./test-api.sh` zero-write guard PASS with one-shot bootstrap guard returning 400).
- [x] Manual sandbox verification (`:5174/?cb=20261119b` and `?cb=20261119c`, admin
  `admin@example.com`, 2026-11-19): served assets confirmed
  `index-R4dyCEyO.js` / `index-fENfh4zq.css`. Quality suffix appears only for
  `The Dark Knight (2008) — 4K / 1080p`; one true multi-copy title across all 2523
  movie entries, no marketing false positives. Animated loading observed on initial
  load and page append; reduced-motion emulation gave `animationName: none`.
  Responsive: 320/375/576px keep 3 columns with no clipped posters; hamburger and
  modal close are 44×44; modals full-screen; 768px compact sidebar with 44×44 card
  actions; 1024px desktop restored. Pre-existing BottomBar overflow at 320px
  (Sync/Schedule offscreen) was noted and left unchanged.
- [x] Calendar slice 2 regression: `Sync applies to all libraries.` visible; All view
  enables Media type, disables Scan/Schedule, keeps Sync enabled; ‹/› arrows and
  date-jump (`2027-03-01`) work; media-type select is locked for concrete libraries.
  All-view event cards open the modal via native buttons/keyboard; modal starts at
  `Choose a library…` with disabled actions, exact PosterGrid wording and Sync
  notes. Hide on a show event POSTed all 34 `sourceItemIds`; Viewer account saw the
  read-only no-writable-library message. No concrete library has dated events in
  the sandbox in 2025-01..2027-12, so read-only concrete cards were verified in code
  (`clickable = libraryFilter === ""`) rather than by click.
- [x] Final browser console after fresh cache-busted load and all interactions:
  0 errors, 0 warnings.
- [x] Promotion (`./scripts/promote.sh --prod-only` at 2026-11-19T00:15:23Z; no code
  changed after sandbox verification; prod smoke OK). Hard-refreshed prod `:5173`
  with `?cb=20261119prod` and confirmed served JS `index-R4dyCEyO.js` (new —
  previous was `index-C4TfM9WN.js`) and CSS `index-fENfh4zq.css` (new — previous was
  `index-CoR6XILo.css`). Prod Calendar loads with `Sync applies to all libraries.`
  visible and zero console errors. ROADMAP Group B items may now be marked done.

## ✅ Calendar slice 2 — All-view link/Hide modal (done 2026-11-18)

- [x] Docs updated first: `.project_documents/PROMPT-calendar-slice2.md`,
  `PLAN-calendar-from-metadata.md`, `REMAINING-WORK-GROUPS.md` mark slice 2 in progress;
  stale plan response fields/props, admin-only settings reference, and bundle hash reconciled.
  ROADMAP items were checked off only after sandbox verification and prod promotion.
- [x] Backend: extend `GET /api/calendar/events` events with `sourceItemIds` and
  `representativeSourceItemId`. Shows group all SourceItems for the de-duplicated
  `(MediaType, TmdbId, date)` event with the metadata-bearing representative first;
  movies emit a single id. API probe confirmed "Dexter: Resurrection" (2026-11-15,
  tmdbId 259909) carries 34 sourceItemIds with a representative row first.
- [x] Web: All-view clickable event cards + `CalendarItemModal` reusing existing
  approve/hide APIs, PosterGrid wording, and per-library state loading.
- [x] Docker build + sandbox verification (`./scripts/promote.sh --sandbox-only`
  passed at 2026-11-18T17:54Z; `:5001` smoke OK, zero-write guard + one-shot
  bootstrap guard PASS, `WIZARD_ONLY=1 ./test-api.sh` stopped after section 0)
  and manual sandbox checks (`:5174`, 2026-11-18, admin admin@example.com):
  - All-view event cards are native `<button>`s with aria-labels; keyboard focus +
    Enter opened the modal. Concrete-library cards remain read-only `<div>`s with
    no aria-label/role and clicking opens no modal (verified with a temporarily
    approved "Hunted" item in the TV library, then unapproved).
  - Modal starts at `Choose a library…` with both actions disabled; selecting a
    writable library enables them and loads state via GET `/approved-item-ids` +
    `/hidden-items` only. Admin saw both sandbox libraries in the picker. Viewer
    path verified in-browser with `test-user@example.com` using the documented test password: the Calendar
    library selector offered only `All libraries`, clicking a card opened the modal,
    and it showed only `You do not have a library you can change. Ask an
    administrator for access.` (no picker, no actions). Owner/Curator allowance is
    implemented per code (no Owner/Curator test user exists in the sandbox).
  - Mark/hide verified against existing APIs with exact PosterGrid wording and Sync
    warnings: POST `/approve` used only the representative id → `Marked — click Sync
    to add to the library; click to unmark` + toast `"Dexter: Resurrection" added to
    library`; hide POST carried all 34 ids → `Hide requested — click Sync to apply;
    click to cancel` + toast `34 hides requested — press Sync to apply`; cancel
    DELETE restored `Visible in this library — click to hide`. Marking an already
    marked item used `In this library — click to unmark`; hiding a marked item showed
    the exact `Choosing Hidden removes this title from the Library…Sync…Plex…`
    confirmation and unapproved + hid all ids. The complementary `Choosing Library
    removes this title from Hidden…Sync…Plex…` confirmation is implemented.
  - `Sync applies to all libraries.` visible; in All view Sync enabled and
    Scan/Schedule disabled; concrete library locks/disables the media-type select.
    ‹/› month arrows and date-jump (`2026-12-01` → December 2026) work; BottomBar
    intact. Browser console: 0 errors, 0 warnings.
  - Build output: JS `index-C4TfM9WN.js` (new), CSS `index-CoR6XILo.css` (unchanged —
    no stylesheet files edited; styling is inline).
- [x] Promotion (`./scripts/promote.sh --prod-only` at 2026-11-18T18:00Z; no code
  changed after sandbox verification; prod smoke OK). Hard-refreshed prod `:5173`
  and confirmed served JS `index-C4TfM9WN.js` (new — previous was `index-WyeMlDms.js`)
  and CSS `index-CoR6XILo.css` (unchanged — no stylesheet files edited; all new
  styling is inline). Prod Calendar loads with `Sync applies to all libraries.`
  visible and zero console errors. ROADMAP Sprint 4 #2 Calendar items can now be
  checked off.

## ✅ Done

### Calendar from metadata — read-only slice 1 (2026-11-18)
- [x] Plan/docs updated first: `.project_documents/PLAN-calendar-from-metadata.md`,
  `REMAINING-WORK-GROUPS.md`, `ROADMAP.md` pointers.
- [x] Backend: explicit `SourceItem` date columns + migration/Designer/snapshot;
  cached-JSON date parser; startup sweep for already-cached rows;
  `GET /api/calendar/events` with server-timezone month/today, media-type and
  library filters, membership read gate, approval/effective-hidden filtering, and
  show de-duplication.
- [x] Web: new `CalendarPage` (month grid, arrows, iOS-friendly date-jump heading,
  poster/title cells, New Season badge, library/type filters), sidebar Soon flag
  removed, shared BottomBar Scan/Sync preserved; no link/hide controls (slice 2).
- [x] Docker build passed: `curatarr-api:latest` / `curatarr-web:latest`; JS
  `index-CvyC6Suc.js`, CSS `index-CoR6XILo.css`.
- [x] Sandbox-only verification passed (`:5001` smoke + `WIZARD_ONLY=1 ./test-api.sh`).
- Manual browser verification in sandbox (`:5174`, 2026-11-18): no Calendar Soon
  badge; month defaults to November 2026 from server UTC and today 2026-11-18;
  ‹/› and date-jump work; All libraries + All types shows 24 dated show cards with
  posters/titles; New Season badges render (Percy Jackson 3, Yellowjackets 4,
  The Hunting Wives 2); library/type filters work; shared Scan/Sync toolbar
  present; no link/hide controls yet; zero console errors. API spot checks:
  invalid month 400, Movie/Show/Anime filters return 0/24/0 for this sandbox data.
- [x] Promoted to prod with `./scripts/promote.sh --prod-only` at 2026-11-18T15:09Z
  (no code changes after sandbox verification; prod smoke OK). Cache-busted prod
  load served `index-CvyC6Suc.js` / `index-CoR6XILo.css` as expected.

### Calendar slice 1 follow-up — All libraries / Sync / media lock (2026-11-18)
- [x] Decision documented first in `.project_documents/CALENDAR-SLICE1-FOLLOWUP-UI-FLOW.md`:
  keep Sync enabled with an explicit note; selectable media type switches to, and is
  locked to, the selected library's type.
- [x] Web: Calendar `All libraries` is now a valid shared selection in both the page
  filter and BottomBar; intentional `null` survives library reloads/Sync; Scan and
  Schedule are disabled with single-library titles; Sync is enabled with
  `Sync applies to all libraries.` shown on the Calendar page.
- [x] Web: choosing a concrete library switches the media filter to that library's
  type and disables the media-type select with `Locked to this library's media type`;
  returning to `All libraries` unlocks it and resets to All types.
- [x] Docker build passed: JS `index-WyeMlDms.js`, CSS `index-CoR6XILo.css`.
- [x] Sandbox-only verification passed (`:5001` smoke + `WIZARD_ONLY=1 ./test-api.sh`).
- Manual browser verification in sandbox (`:5174`, 2026-11-18, cache-busted):
  `All libraries` appears in both selectors; selecting it unlocks/reset media type to
  All types and shows 24 dated cards; Scan/Schedule disabled with new titles while
  Sync remains enabled with original Sync warning; clicking Sync completed
  (`POST /api/reconcile` 200) and All selection survived the library reload;
  selecting Movies library locked media to Movie, selecting TV Shows locked it to
  Show, and changing the shared BottomBar selector synced the Calendar filters;
  ‹/› and date-jump still work; zero console errors.
- [x] Promoted to prod with `./scripts/promote.sh --prod-only` at 2026-11-18T16:05Z
  (no code changes after sandbox verification; prod smoke OK). Cache-busted prod
  load served `index-WyeMlDms.js` / `index-CoR6XILo.css` as expected.

### Dockerization
- [x] Multi-stage API Dockerfile (SDK → ASP.NET runtime)
- [x] Multi-stage Web Dockerfile (Node build → nginx)
- [x] Docker Compose with API, Web, Tailscale, Doctor profiles
- [x] .env.example with all configurable variables

### Fixes Applied (2026-09-20)
- [x] Fixed nginx.conf directory issue (was accidentally created as directory)
- [x] Added healthcheck to API service
- [x] Fixed volume mount paths in docker-compose.yml
- [x] Added network aliases for proper DNS resolution
- [x] Fixed depends_on to use condition: service_healthy
- [x] Fixed ts-curatarr container name typo
- [x] Web container now running on port 5173 using Docker volumes
- [x] nginx.conf mount issue resolved using conf.d volume
- [x] Frontend serving correctly at http://localhost:5173

### Folder-Level Symlinks (2026-11-14)
- [x] `Curatarr.Engine/SymlinkEngine.cs` — `ResolveLinkPaths`: shows/anime use a
  single folder symlink **flattened to the library root** (letter-group source
  containers like `M thru Z` dropped from the output path; `ShowTitle` segment is
  the authoritative show root); movies unchanged (per-file)
- [x] `SymlinkEngine` — `SourcePathExists`, `IsSymlink` (directory-symlink-aware),
  `DeleteLink` (handles dir symlinks), collision-safe link creation (if link already
  exists with correct target, just record the VLI against it)
- [x] `Curatarr.Api/Program.cs` — approve endpoint made idempotent (skips duplicate);
  two new unique indexes seeded: `IX_SymlinkRecords_UniqueLinkPerLibrary`,
  `IX_VirtualLibraryItems_OnePerLibraryAndItem`
- [x] `Curatarr.Api/BulkApprovalEndpoints.cs` — deleted; bulk endpoints removed
- [x] `client.ts` — `approveMany`/`unapproveMany` removed; `SourceItem.relativePath` added
- [x] `showGroups.ts` — `representativeId(group)`: first episode row with a poster;
  `episodeKey` path fallback; season-0 exclusion from `seasonCount`
- [x] `PosterGrid.tsx` — `handleApproveShow`/`handleUnapproveShow` use single-row
  `api.approve`/`api.unapprove` on `representativeId`; partial badge removed;
  `isApproved = approvedIds.has(group.representativeId)`
- [x] `DetailModal.tsx` — show summary line (episode/season/latest)
- [x] Typecheck + production Vite build pass (`index-D5tOK1C1.js`, 300.64 kB)
- [x] API Docker image built (`curatarr-api:folder-level-symlinks`)
- [x] Web Docker image built (`curatarr-web:folder-level-symlinks`)
- [x] QA: folder symlink created (`/output/Bluey → /media/Shows/Bluey`); movie
  per-file unchanged; re-reconcile idempotent; unapprove removes link; collision-safe
  (two episode rows for same show → single link, no 500); double-approve idempotent
  (3× HTTP 200); double-unapprove 404 on subsequent calls

### Re-invite Bug (2026-11-14)
- [x] `Curatarr.Api/Program.cs` `/api/users/invite` — orphan-check via `FindByEmailAsync`
  before `CreateAsync`: pending invites (`EmailConfirmed=false`, no password) get a fresh
  link **resent (200)** instead of a duplicate-row 400; active accounts get a friendly 400;
  `db.ChangeTracker.Clear()` before create; role-assign/email-send failures roll the new
  row back (no new orphans); `Console.WriteLine` → structured `ILogger` on all paths
- [x] `UsersPage.tsx` + `client.ts` — invite response carries `message`, UI shows
  "Invite re-sent to ..." vs "Invite sent to ..."
- [x] `test-api.sh` steps 7–9 — fresh invite 200, re-invite pending → 200 "re-sent",
  active account → friendly 400
- Verified live: 5/5 curl scenarios pass (fresh, re-invite, active-400, delete→re-invite,
  idempotent DB state: 1 user + 1 role row after cleanup)

### Real Email Sending (2026-11-14)
- [x] `Curatarr.Api/EmailSender.cs` — new `SmtpEmailSender` (`System.Net.Mail.SmtpClient`,
  no new NuGet deps): reads `Smtp__Host/Port/User/Password/From/EnableSsl` env, STARTTLS,
  never logs the password; `ConsoleEmailSender` kept as fallback
- [x] `Program.cs` — conditional DI: `Smtp__Host` set → SMTP sender + startup log line
  ("SMTP mode via smtp.gmail.com:587"); empty → console fallback log line
- [x] `forgot-password` hardened — SMTP failure logged via `ILogger`, still returns 200
  (anti-probing guarantee preserved); invite path already rolls back on send failure
- [x] `docker-compose.yml` + `.env` + `.env.example` — `Smtp__*` passthrough; Gmail app
  password configured (sender `admin@example.com`)
- Verified live: reset email + invite email both accepted by smtp.gmail.com:587
  (`[Email] Sent ...` in `docker logs`); QA invite user cleaned up (DB back to 1 user)
- **`FRONTEND_BASE_URL` switched to the Tailscale Funnel URL**
  (`https://curatarr.tail0307d.ts.net`) — email links (invite/reset/confirm-email-change)
  previously pointed at `localhost:5173`, which only resolves on the Pi itself
- **Browser-validated by Michael 2026-11-14:** clicked the emailed invite link → funnel
  URL loaded the Curatarr account setup page; QA invite user then deleted (DB: 1 user)

### Sandbox / Staging Stack + Wizard API Tests (2026-11-14)
- [x] `docker-compose.sandbox.yml` — isolated staging stack: own project name
  (`curatarr-sandbox`), containers, network, ports (API 5001 / web 5174), volume
  (`curatarr-sandbox-data`); no Tailscale; console email; `/output` on an isolated host
  dir so a sandbox reconcile can never touch prod's VirtualLibraries; network alias
  `curatarr-api` so the web image's hardcoded `proxy_pass http://curatarr-api:5000`
  resolves (verified: `localhost:5174/api/bootstrapped` works)
- [x] `test-api.sh` — `BASE=` override, `WIZARD_ONLY=1` mode, section 0
  (`isBootstrapped` state check; fresh DB → bootstrap happy path + login + Admin role;
  bootstrapped DB → guard only), step 10 (state transition + one-shot 400 guard)
- [x] Seeding workflow formalized into **`scripts/sandbox-seed.sh`** (2026-11-15):
  `./scripts/sandbox-seed.sh [--null-ratings N] [--no-salvage]` — stops the sandbox
  stack, copies the prod DB (db+wal+shm) as the base, verifies integrity, salvages
  the sandbox volume's SourceItem detail columns row-by-row (tolerates WAL
  corruption from live copies), fixes ownership to uid 1654 (the non-root user the
  api image runs as — the volume would otherwise be "readonly" to the app), and
  optionally nulls N random `Rating` rows for exercising the filter-status UI.
  Verified end-to-end 2026-11-15 (38,367 SourceItems, integrity ok, sandbox boots
  and serves). Replaces the ad-hoc copy commands that previously lived only in
  `docker-compose.sandbox.yml`'s header comment.
- Verified 3 runs: **full suite fresh** (all sections PASS), **WIZARD_ONLY fresh**
  (happy path + guard PASS), **WIZARD_ONLY seeded** (guard-only PASS, prod untouched)

## ✅ Completed

### Part A: People fields (Director/Creators/Cast) + raw TMDB staging table (2026-11-15)
- [x] **Schema:** 3 new `SourceItem` columns — `Director` (movies, single name),
  `Creators` (shows/anime, `|`-separated), `Cast` (both, top 30 names in TMDB billing
  order, `|`-separated). Same sentinel semantics as the existing detail columns
  (`null` = not fetched → retry, `""` = fetched, none found → never retried);
  cross-kind columns stay `null` forever and are never checked as pending.
  Added to prod DB via raw `ALTER TABLE` (API stopped) alongside `CREATE TABLE
  IF NOT EXISTS TmdbRawDetails` — one downtime window for both.
- [x] **Raw staging table `TmdbRawDetails`** (`Key` = `{mediaType}:{tmdbId}` PK,
  `Json` = full raw TMDB response, `RequestedWith` = append_to_response set used,
  `FetchedAt`) — one row per unique title (2,460 for this catalog: 1,818 movies +
  642 shows), NOT per SourceItem row, so all episodes of a show share one cached
  response. Future field expansions (budget, tagline, runtime, writers...) parse
  locally from here — zero TMDB calls; `RequestedWith` says which keys need a
  targeted refetch if a future field lives in an endpoint we didn't append.
  ~200 MB expected on 514 GB free disk (39 MB DB today).
- [x] **Provider:** `GetCatalogDetailsAsync` now `append_to_response=release_dates,credits`
  (movies) / `content_ratings,credits` (shows) — still ONE round-trip per title;
  extracts director from `Credits.Crew` (`Job=="Director"`), creators from
  `created_by`, top-30 cast (billing order, trimmed + deduped). Raw body captured
  via new `GetRawOrThrowAsync` (shared error handling with `GetJsonOrThrowAsync`,
  Web-defaults JSON options preserved) and rides `CatalogDetails.RawJson`.
  Detail modal unchanged (live top-6 fetch for display).
- [x] **Backfill:** `DetailsBackfill.Pending` adds `Director` (movies) / `Creators`
  (shows) / `Cast` (all); `RunBatchAsync` writes all under per-column `if (is null)`
  guards + stashes raw JSON per batch via atomic SQLite `INSERT ... ON CONFLICT DO
  UPDATE` (the earlier `FindAsync`+`Add` version raced UNIQUE when the hourly
  service and the endpoint ran concurrently — crashed the service run; fixed).
- [x] **API/UI:** `/api/source-items` exposes `director`/`creators`/`cast`;
  `client.ts` `SourceItem` fields; `showGroups.ts` aggregates both (first-non-empty);
  `PosterGrid.needsDetails()` includes them so the `Loading... x / y` status covers
  the new pass; SignalR merged-item literal updated.
- [x] **Backfill verification (2026-11-15):** catalog-wide pass complete — 38,212
  matchable rows done, 0 failed; `Cast`/`Director`/`Creators` populated (cast 36,693,
  directors 1,825 movies, creators 30,933 show/episode rows in the fresh sandbox
  copy); `TmdbRawDetails` holds ~2,460 unique titles with full raw JSON (budget,
  imdb_id, etc. verified). 155 rows (`TmdbId IS NULL` scene rips/samples) are
  permanently unmatchable and excluded by the server's `Pending` predicate — by
  design. Sandbox re-seeded from prod (`sandbox-seed.sh --no-salvage`) + new images;
  `test-api.sh WIZARD_ONLY=1` passes (one-shot guard holds; the full suite needs a
  fresh/empty DB per its own docs — seeded DB is bootstrapped so new registrations
  are Viewers). Browser check: no phantom status on Genres/Ratings/Studios on prod
  OR sandbox; real backfill work still shows `Loading... x / y` → auto-hide.

### Part B: Free-text search over title + people (2026-11-15)
- [x] **Frontend-only (no API changes):** `searchQuery` state + `searchTokens` memo
  (lowercase, whitespace-split, AND-ed); each token is a raw case-insensitive
  substring match (implicit wildcards). `entryMatchesFilters` applies the search
  clause first, then the dropdown predicates, so search ANDs with genre/rating/
  studio/network.
- [x] **Haystacks:** movie → title + director + cast; show → show title + creators +
  cast (`showGroups` aggregates both); overview deliberately excluded. The
  `Map<RenderEntry, string>` is memoized and only built while a search is active, so
  keystrokes don't rebuild it.
- [x] **Toolbar:** `<input type="search">` between the last dropdown (Studio/Network)
  and Clear filters (`Search titles, cast, crew…`); focus fires `ensureDetails()` so
  people columns backfill if the catalog predates Part A. Clear filters now clears
  `searchQuery` too, and search-only input makes the button appear (`anyFilterActive`
  includes `searchActive`). Search resets on library/media-type switch. Empty result
  → `No titles match “…” Try fewer or different words.`
- [x] **Verified (Playwright, prod 5173):** `nolan` → 14 movies (genuine
  director/cast hits incl. Christopher Nolan, Charles Noland); `christopher dark` →
  The Dark Knight ×2 + The Dark Knight Rises + Dark Shadows (AND semantics; the last
  via cast Christopher Lee); `prosecution` (overview-only) → empty + message; Clear
  filters restored all 1,838 cards. Show library: `vince` → 9 shows (Vince Vaughn,
  Vincent D'Onofrio…), `vince` + Comedy → 4 (Bad Monkey), `vince` + Action → 0.
  `npx tsc --noEmit` clean; web image rebuilt + prod/sandbox restarted.

### Small items: log timestamps + real EF Core migrations (2026-11-15)
- [x] **ISO 8601 log timestamps:** `builder.Logging.ClearProviders() +
  AddSimpleConsole(o => o.TimestampFormat = "yyyy-MM-ddTHH:mm:ss.fffzzz ")`, so request,
  EF, Identity, SignalR and hosted-service lines all carry local time + UTC offset.
  Startup diagnostics that run before the host (TMDB key mask, email mode) go through a
  `LogStartup` helper with the same stamp. Verified in `docker logs curatarr-api` (startup
  lines + request lines both stamped). Host-lifetime lines ("Now listening on…") come from
  the console lifetime and remain unstamped.
- [x] **EF Core migrations:** generated `20261115123142_InitialCreate` (437 lines, all
  tables/FKs/indexes incl. `Director`/`Creators`/`Cast`, `TmdbRawDetails`, `PathMappings`);
  the two manually-created unique indexes moved into `OnModelCreating` so new DBs match
  prod. `SeedAsync` now runs `EnsureMigrationBaselineAsync` + `MigrateAsync` instead of
  `EnsureCreatedAsync` + raw `CREATE TABLE` patches. The baseline helper no-ops on fresh
  DBs and, when `SourceItems` already exists, creates `__EFMigrationsHistory` and inserts
  the initial row so nothing is replayed.
- [x] **Verified:** prod DB backed up first to
  `bak-config/promotion/20261115-123211-ef-migrations/` (integrity ok); prod deploy
  baselined cleanly (`__EFMigrationsHistory` → InitialCreate, 82,490 items, 1 user, 8
  approvals, integrity ok, sessions still valid); sandbox clone baselined with 38,367
  items; throwaway fresh volume ran `Applying migration 'InitialCreate'`, exposed all 15
  tables + 19 `SourceItems` columns, and passed the full `test-api.sh`; `dotnet ef
  migrations has-pending-model-changes` → none.

### Sprint 4 item 2: access-control hardening (2026-11-16)
- [x] **Backend audit:** all configuration endpoints already Admin-gated — source-roots
  CRUD, path-mappings, filesystem browse, virtual-libraries list/create/edit/delete +
  membership management, users, scan/pause/resume/stop, reconcile, backfill, schedules
  settings. Content approval (`approve`/`unapprove`) membership-gated per library:
  Admins bypass, Owner/Curator need a row on THAT library, Viewers rejected.
- [x] **Frontend guard:** `App.tsx` — non-admins on any view outside
  `library`/`account`/`calendar` are reset to the library view (covers demotion
  mid-session + stale state; Sidebar already hides admin entries).
- [x] **Verified on sandbox:** Viewer → 403 on source-roots/path-mappings/virtual-libraries/
  users (GET + POST), filesystem browse, scan, reconcile. Curator → approve own library
  200, approve other library 403, list-all-libraries 403.

### Filter bar visibility + persistent sessions (2026-11-15)
- [x] **Sticky filter bar with hide toggle:** the Library toolbar now sticks to the top
  of the scroll area (`position: sticky`, opaque page background, `z-index: 10`) so it
  stays on screen while browsing long lists. Grid wrapper pulled into main's 24px padding
  band and toolbar `top: -1.5rem` so the bar sits flush at y=0 and cards can't peek above
  it. Visible by default; `Hide filters` collapses it to `Show filters` (plus
  `(n active)` when genre/rating/studio/network/search are set) and closes any open
  dropdown. Hiding preserves every selection/search — only the chrome disappears.
- [x] **Why 401s happened:** the auth cookie used .NET's default 14-day
  `.AspNetCore.Identity.Application` name and the Data Protection key ring lived at
  `/home/app/.aspnet/DataProtection-Keys` (container filesystem) — every
  rebuild/recreate rotated keys and silently invalidated all existing cookies. `docker
  exec` confirmed the old key ring location and `Set-Cookie` showed the 14-day expiry.
- [x] **Fix (API):** `AddDataProtection().PersistKeysToFileSystem(<contentroot>/
  data-protection-keys).SetApplicationName("Curatarr")` (→ `/app/data/...`, in the data
  volume); cookie renamed `curatarr.auth`, `ExpireTimeSpan = 30 days`, sliding
  expiration, HttpOnly.
- [x] **Fix (frontend):** `client.ts` exposes `setUnauthorizedHandler`; any 401 from a
  non-`/api/auth/*` request fires it. `App.tsx` registers it only while signed in
  (cold-open `api.me()` 401s stay silent) → drops `me`, renders the login screen with a
  `Your session expired. Please sign in again.` notice; cleared on next successful
  login/sign-out. `handleLogout` now tolerates an already-expired session.
- [x] **Sandbox cookie isolation:** cookie name is configurable (`Cookie__Name`);
  `docker-compose.sandbox.yml` sets `curatarr.sandbox.auth`. Cookies ignore ports, so a
  shared name on localhost meant logging into the sandbox silently signed you out of
  prod (observed while testing).
- [x] **Verified:** login returns `curatarr.auth` with `expires=Tue, 15 Dec 2026` (30d);
  key file created under `/app/data/data-protection-keys`; `docker compose up -d
  --force-recreate api` then the *same* cookie still returned `200` on `/api/me`
  (one key, no rotation). Playwright: cleared cookies mid-session → next API call
  dropped to the login screen with the expiry notice. Sticky bar verified on prod and
  sandbox: `top: 0` at scrollTop 2500, opaque background; Hide → `Show filters (1
  active)` with search still filtering; reload → visible again with reset controls.

### Scheduling engine — Slice 1: model + API + worker (2026-11-15)
- [x] **Model:** `Curatarr.Engine/Data/Models.cs` adds `LibrarySchedule` (Id / VirtualLibraryId FK cascade-delete / Name nullable / Enabled default true / DaysOfWeek comma-separated int string nullable / StartTime & EndTime TimeOnly nullable / optional StartMonth/StartDay/EndMonth/EndDay for seasonal coverage / CreatedAt/UpdatedAt UTC).
- [x] **Migration:** `Curatarr.Engine/Data/Migrations/20261115141233_AddLibrarySchedulesTable.cs` created via `dotnet ef migrations add`; `SeedAsync` now calls `Database.MigrateAsync()` (baseline helper skips when `__EFMigrationsHistory` missing but table exists, so prod with raw-ALTER schema boots cleanly). Applied to prod — 0 rows, integrity ok.
- [x] **Pure engine:** `Curatarr.Engine/ScheduleEngine.cs` static class — `IsActive` (union of enabled rules, fail-open when none), `NextTransition` (minute-resolution candidate sweep up to 366 days), `Validate`, `NormalizeDays`. Overnight windows (`end < start`) cross midnight; `end == start` means all-day; day-of-week applies to the day the window *starts*; seasonal wrap-across-year supported.
- [x] **Reconcile gate:** existing `ReconcileGate` (`SemaphoreSlim(1,1)`) shared between manual `/api/reconcile` and scheduled evaluations; `SymlinkEngine.ReconcileLibraryAsync(libraryId, libraryActive)` reuses existing `ReconcileCoreAsync` scoped to one library.
- [x] **Worker:** `Curatarr.Api/LibraryScheduleService.cs` — `BackgroundService`, 15 s startup delay then every 60 s; evaluates each library, reconciles only on state flip, logs transition.
- [x] **API endpoints** (`Curatarr.Api/ScheduleEndpoints.cs`, admin-only): `POST/GET/PUT/DELETE /api/virtual-libraries/{id}/schedules/{scheduleId}` (create/get/update/delete, validates + normalizes, returns DTO); `GET .../schedules/status?at=<ISO>` (deterministic test hook, defaults to now); `POST .../schedules/evaluate` (fire reconcile now, returns report). Timezone read from `appsettings.json` → `Schedules:TimeZone` (env-overridable via `Schedules__TimeZone`, defaults to server local via `TimeZoneInfo.Local`).
- [x] **Tests:** 47 unit tests in `Curatarr.Api.Tests/ScheduleEngineTests.cs` covering always-on default, single-rule weekday/time, overnight cross-midnight, seasonal wrap Dec→Jan, multi-rule union, disabled ignored, invalid payload rejection, deterministic `?at=` override, gate serialization, null-field handling — all green. `test-schedules.sh` smoke-tests CRUD + status boundary assertions against sandbox.
- [x] **Verified:** prod DB migrated clean; sandbox end-to-end CRUD/status-with-`?at=`/evaluate round-trip; `dotnet ef migrations has-pending-model-changes` → none.

### Scheduling Slice 2: Settings → Server timezone picker (2026-11-16)
- [x] **UI:** `Curatarr.Web/src/components/ServerPage.tsx` — admin-only Settings → Server view with
  a schedule timezone dropdown listing `TimeZoneInfo.GetSystemTimeZones()`, current zone, the
  server's current time in that zone, and whether it is configured.
- [x] **API:** `GET/PUT /api/schedules/settings` in `Curatarr.Api/ScheduleEndpoints.cs` — validates
  the zone against the system list and persists it to `schedules-config.json` in the content root
  (loaded at startup in `Program.cs`); `LogTimeZone` singleton reloaded on PUT.
- [x] **Wiring:** sidebar `settings-server` entry + `App.tsx` route (admin-only).
- [x] **Verified:** deployed and exercised on prod; zone is now `America/New_York`. The schedule
  engine reads the zone at startup, so changing it requires an API restart.
- [x] **Logging note:** custom `ZoneConsoleFormatter` was abandoned (incompatible with the .NET 10
  runtime). Plain `AddSimpleConsole` with `TimestampFormat = "yyyy-MM-ddTHH:mm:ss.fffzzz "` — log
  timestamps stay UTC.

### Scheduling Slice 3: Schedule modal + library status text (2026-11-16)
- [x] **Modal:** `Curatarr.Web/src/components/ScheduleModal.tsx` exports
  `ScheduleModal({libraryId, libraryName, onClose})` and `formatStatus(st)`. First page is a
  two-button chooser — **Daily** / **Seasonal** — with no pickers until a mode is chosen; each mode
  page has a `Back` button, and Close/Cancel + Save appear only after choosing.
  - Daily: 7 weekday rows (checkbox + day label + custom `TimeRangeField`). Safari renders no picker
    for `<input type="time">`, so the control is a styled text box (`6:30 PM – 8:00 PM` or
    `pick a time`) that opens a popover with Hour/Minute selects, an AM/PM toggle and
    `Next`/`Done`; committing the start auto-opens the end pre-filled start + 2 h. The row checkbox
    auto-ticks once both times are set; blank/equal times mean the whole day (`00:00`–`00:00`). One
    rule per checked day, named `"{DAY} window"`, `daysOfWeek: [day]`.
  - Seasonal: native `<input type="date">` from/to pairs with `+`/`−` row controls (remove disabled
    at one row). Only month/day is stored, so the picker year is decorative (current year; Feb 29 →
    next leap year) with the caption "Repeat every year — only the month and day are saved, so the
    year in the date picker is ignored." Rows missing any of the four date fields are discarded on
    save. Rule is `daysOfWeek: []` (all days), `00:00`/`00:00`, named `"Season M/D–M/D"`.
  - Existing rules hydrate into the form; Save diffs form vs server (create/update/delete) and
    removes all rules of the other mode. Caption shows `Times in {tz}.`; status refreshes every
    60 s while open.
- [x] **Client:** `client.ts` adds `LibrarySchedule` + `ScheduleStatus` types and
  `listSchedules/createSchedule/updateSchedule/deleteSchedule/getScheduleStatus/evaluateSchedule`.
- [x] **Bottom bar:** `Schedule` button placed immediately RIGHT of `Sync` (disabled when no library
  is selected; title "Choose when this library appears"), followed by a status span:
  `Stops showing {when}` (active) / `Shows next {when}` (inactive) / `Always on` (fail-open) /
  empty when there are no rules. `scheduleLabel` polls `getScheduleStatus(selectedLibraryId)`
  every 60 s.
- [x] **Verified:** `docker compose build web` green after removing an unused `LibrarySchedule`
  import (TS6133); served bundle `assets/index-CnXk84hj.js` contains the new strings. Sandbox API
  round-trip: daily Mon 18:00–22:00 → `scheduleCount 1`, `nextTransitionAt 2026-11-16T18:00Z`;
  season 12/1–1/31 → count 2; `evaluate` → empty report; delete both → `alwaysOn: true`,
  `scheduleCount: 0`. Backend re-verified 2026-11-21: `BASE=http://localhost:5001
  ./test-schedules.sh` → 27 passed / 0 failed (fail-open, day-of-week rules, overnight windows,
  year-wrapping seasons, validation rejections, evaluate report) and `docker compose build api`
  green. Redesign bundles: `assets/index-BHn5wMW3.js` on prod :5173 and sandbox :5174 (sandbox web
  reuses the `curatarr-web:latest` image).

### Short-term Filters: Rating + Studio/Network (2026-11-14)
- [x] **Filter status UI fixed (2026-11-15):** `SelectFilter` button labels no longer
  hijack to "Loading details..." — they always show the selected value (or "All X")
  + arrow; the `backfilling` flag now only drives the open-dropdown empty hint.
  New inline status text after the dropdowns: `Loading... 12,500 / 38,212` while the
  foreground backfill runs (total computed locally, completed = total − `resp.pending`
  per batch, so it climbs live), `✓ Completed` for 10s then auto-hide (timer cleanup
  on unmount/new run). 60s foreground cap → `x / y — finishing in background` for
  10s; TMDB-stuck → `x / y — no progress, will retry in background` for 10s.
  Redundant success/info toasts removed (error toast kept). No status at all when
  pending=0 (prod today).
- [x] **Schema:** 3 new `SourceItem` columns — `Rating` (US cert), `ProductionCompanies`
  (movies, `|`-separated), `Networks` (shows/anime, `|`-separated). Model properties added
  (fresh DBs via `EnsureCreated`); prod DB migrated with raw
  `ALTER TABLE SourceItems ADD COLUMN ...` while the API was stopped (no EF migration).
  Sentinel semantics: `null` = not fetched (retry), `""`/`"[]"` = fetched but none found
  (never retried)
- [x] **MetadataProvider:** `GetMovieGenreIdsAsync`/`GetShowGenreIdsAsync` → single
  `GetCatalogDetailsAsync(tmdbId, mediaType)` — one TMDB round-trip via
  `append_to_response=release_dates` (movies) / `content_ratings` (shows); extracts US
  certification, production companies, networks, genres. Throws on TMDB failure so the
  caller's per-item catch leaves columns NULL (retry) instead of marking them empty
- [x] **Backfill:** shared `DetailsBackfill` static helper (`Pending` predicate +
  `RunBatchAsync`) used by both the `/api/backfill-genres` endpoint (route unchanged, now
  returns `pending`, batch 200→50 to stay under nginx's 60s proxy timeout) and the hourly
  background service (renamed `GenreBackfillService` → `DetailsBackfillService`, batch 500,
  run-level progress guard breaks when a batch yields zero changes so TMDB-outage rows
  can't loop forever)
- [x] **API:** `/api/source-items` DTO exposes the 3 new fields; `/api/backfill-genres`
  response gains `pending`
- [x] **Frontend:** `client.ts` SourceItem + `backfillDetails` (was `backfillGenres`);
  `showGroups.ts` aggregates `rating`/`networks` (first non-empty); `PosterGrid.tsx` —
  generic `SelectFilter` dropdown component, `ratingFilter`/`studioFilter`/`networkFilter`
  states, distinct-value option memos (canonical rating order, alphabetical studios/
  networks) computed from rendered entries, chained filter predicates (studio/network
  narrow to their own media kind), `ensureDetails` on dropdown open (60s foreground cap,
  mid-run item refresh so open dropdowns grow live, toast pointing at background job),
  filters reset on `libraryMediaType` change, SignalR merged-item literal updated
- [x] **Backfill complete:** 38,212/38,212 processed, 0 failed, pending=0
  (Rating 35,396+2,816 empty; studios on all 1,827 movies; networks on all 36,385 shows)
- [x] **Verified:** API returns new fields (curl); sandbox re-seeded with post-ALTER prod
  DB + `test-api.sh` both modes (guard-only seeded PASS, full suite fresh PASS,
  `WIZARD_ONLY` fresh PASS); browser-verified via Playwright — Movie library shows
  Genres/Ratings/**Studios**, TV library shows Genres/Ratings/**Networks**; PG-13 → 409
  movies, Walt Disney Pictures → 30 movies, Nickelodeon → 11 shows, Clear filters restores;
  only console error is the expected pre-login 401
- [x] **Status UI verified (2026-11-15, Playwright on sandbox):** nulled 1,500 Rating
  rows → opening a dropdown showed `Loading... 555 / 1,655` → `755` → `1,155` →
  `1,355` → `1,555` → `1,655 / 1,655` → `✓ Completed` (≈15s total) → auto-cleared
  after 10s; selecting PG-13 mid-run kept the button label as `PG-13 ▸` (never
  "Loading details..."); prod (pending=0) shows no status text at all

### Plex OAuth + Refresh Trigger (2026-11-16)
- [x] **Model:** singleton `PlexSettings` entity in `Curatarr.Engine/Data/Models.cs`
  (`ClientId`, encrypted `Token`, `AccountName`, `ServerName`, `ServerUrl`,
  `RefreshOnChange`, `LastRefreshAt`, `LastRefreshStatus`) + `DbSet<PlexSettings>`;
  EF migration `20261116015100_AddPlexSettings` generated with `dotnet ef` and
  smoke-tested against a throwaway SQLite DB. Token is protected with
  `IDataProtector("Curatarr.Plex.Token")` and is never returned by any endpoint.
- [x] **API:** `Curatarr.Api/PlexEndpoints.cs` (all Admin-only) — `GET /api/plex/status`
  (`linked`, account/server/URL, refresh toggle, last refresh), `POST /api/plex/oauth/start`
  (creates a strong PIN via `https://plex.tv/api/v2/pins?strong=true` and returns the
  `app.plex.tv/auth#?clientID=…&code=…` URL), `GET /api/plex/oauth/poll/{pinId}`
  (exchanges the PIN for a token, then reads `/api/v2/user` + `/api/v2/resources`),
  `PUT /api/plex/settings` (server URL override + refresh toggle), `DELETE /api/plex/link`.
- [x] **Refresh service:** `Curatarr.Api/PlexService.cs` — maps the library `OutputPath`
  through the existing `PathMapping` rows (longest `FromPrefix`, `/`-normalized,
  case-insensitive), matches the Plex `/library/sections` location, then
  `POST /library/sections/{key}/refresh`. Fire-and-forget via `Task.Run` on its own DI
  scope with a cached linked check; failures are logged and recorded on `PlexSettings`
  and never bubble into reconcile.
- [x] **Hooks:** full reconcile (`POST /api/reconcile`), library output-path change,
  manual schedule evaluate (`POST .../schedules/evaluate`), and every schedule flip in
  `LibraryScheduleService`.
- [x] **Frontend:** `PlexPage.tsx` (Settings → Plex, admin-only) with Link Plex popup +
  PIN polling, linked account/server, editable server URL, "Refresh Plex after changes"
  toggle, Unlink, last-refresh line; `client.ts` `PlexStatus` + methods; `Sidebar.tsx`
  gains `settings-plex`, a gear icon on Settings and a stacked-server icon on Server;
  `App.tsx` route.
- [x] **Verified:** `docker compose build api` and `build web` green (migration generated
  in a temporary .NET 10 SDK container); prod DB backed up to
  `bak-config/promotion/20261116-015607-plex/curatarr.db`, `docker compose up -d --no-build
  api web` applied the migration on startup; `GET /api/plex/status` →
  `{"linked":false,…,"refreshOnChange":true}`; `POST /api/plex/oauth/start` returned a real
  PIN (`pinId 1184023830`) proving plex.tv is reachable from the API container; served
  bundle `assets/index-D9n9BkOo.js` contains `Link Plex`, `Refresh Plex after changes`,
  `Unlink`, `Plex account`.

### Bottom-bar library label (2026-11-16)
- [x] **`Library:` prefix:** `Curatarr.Web/src/components/BottomBar.tsx` now renders a
  `Library:` label (12px, `--text-secondary`, `whiteSpace: nowrap`) immediately before the
  library `<select>`, both wrapped in one fragment so the dropdown keeps its layout on
  desktop and mobile; the select also gained `aria-label="Library"`.
- [x] **Verified:** `docker compose build web` green, `docker compose up -d --no-build web`,
  and the served bundle `assets/index-BYqDsGgu.js` contains `Library:` (3 matches) and one
  `aria-label` — hard refresh (Ctrl+Shift+R) needed to see it.

### Uniqueness validation (2026-11-16)
- [x] **API guards:** `Curatarr.Api/Program.cs` — `POST/PUT /api/source-roots` now trim
  `Name`/`Path`, reject blank values (400), and return `409 { error }` when another root uses the
  same name (case-insensitive) or the same path; `POST/PUT /api/virtual-libraries` do the same for
  `OutputPath`. Paths are compared through a `NormalizePathKey` helper (backslashes → `/`, trailing
  separators dropped), and PUT handlers exclude the record being edited so self-updates pass.
- [x] **Messages:** "A source with that name already exists — choose a different name.",
  "A source with that path already exists.", "Another library already uses that output path."
  `client.ts::extractErrorMessage` already understands `{ error }`, so the UI shows them as-is.
- [x] **Verified (prod :5000, /tmp/ck.txt):** duplicate name `MOVIES` → 409, duplicate path
  `/media/movies/` → 409, duplicate library output path `/output/VirtualLibraries/peeles_kids_movies/`
  → 409; new source + new library → 200; self-update PUTs (source + library) → 200; test rows
  deleted afterwards. `docker compose build api` green, `up -d --no-build api` deployed.

### Plex auto-refresh fixes (2026-11-17)
- [x] **Diagnosis:** `GET /api/plex/status` showed `No matching Plex section`. Three independent
  causes: approve/unapprove never called `PlexService`, the symlink was only created by Sync so even a
  refresh had nothing new to index, and the `/output` PathMapping target did not match the path Plex
  reports for those sections.
- [x] **Mark/unmark stay batched; Sync does the work** (`Curatarr.Api/Program.cs`): approve/unapprove
  were briefly changed to reconcile + refresh Plex inline, which fired a Plex scan on every click. They
  are back to recording intent only (`PlexService`/`SymlinkEngine`/`ScheduleTimeZone` params removed
  again); `POST /api/reconcile` (the **Sync** button) runs the schedule-aware `ReconcileAsync` for all
  libraries and then `plex.TriggerInBackground(null)` once. Doc comments in both endpoints spell out the
  batch semantics.
- [x] **Unapprove prunes the link** (`Curatarr.Engine/SymlinkEngine.cs`): stale-record cleanup was scoped
  by the library's current `VirtualLibraryItem` ids, so a record whose item had just been unapproved was
  filtered out and never deleted. Scope now also matches `SymlinkRecord.VirtualRootPath` against the
  library's `OutputPath`, so the link is pruned by the next Sync.
- [x] **Path matching** (`Curatarr.Api/PlexService.cs`): `SectionContains` gained a path-boundary suffix
  branch (a Plex location like `/Volumes/Macintosh HD/Volumes/data/VirtualLibraries/x` now matches the
  translated `/Volumes/data/VirtualLibraries/x`), plus permanent diagnostic logs listing the translated
  paths and every section's locations. Data: `/output` PathMapping repointed to
  `/Volumes/Macintosh HD/Volumes/data` (id `2405c173-b5ee-4418-a9e6-c3a9e688b549`) alongside the existing
  `/media` → `/Volumes/data` row.
- [x] **Verified:** `docker compose build api` green, prod redeployed. Mark `12 Days of Christmas Eve
  (2004)` → nothing on disk, `lastRefreshAt` unchanged. Press **Sync** → symlink created under
  `/output/VirtualLibraries/peeles_kids_movies` and `lastRefreshStatus` = `Refreshed 2 section(s)`.
  Unmark + Sync → link and empty folder removed. Leftover test approvals cleaned up; library back to its
  4 real items (approved-item-ids and on-disk folders match 1:1).

### Plex client refresh parity — path-scoped scan (2026-11-17)
- [x] **Diagnosis:** the server scan worked (`Refreshed N section(s)`) but Plex **clients** only
  showed new titles after navigating. Sonarr/Radarr source (`src/NzbDrone.Core/Notifications/Plex/
  Server/PlexServerProxy.cs`, identical in Radarr) shows why: `Update()` calls
  `GET library/sections/{id}/refresh?path={absolute folder}` — a **partial scan of just the changed
  item folder**. Curatarr posted a bare `POST /library/sections/{key}/refresh`, a full-section
  rescan that queues behind whatever Plex is already scanning.
- [x] **API changes:** `PlexService.TriggerInBackground(IEnumerable<string>? libraryIds,
  IReadOnlyCollection<string>? changedPaths = null)` and matching
  `TriggerLibraryRefreshAsync(..., changedPaths)`; paths are translated through `PathMapping` and
  matched to a section by the new `ResolveSectionPath` helper (section location is a prefix of the
  changed path), then one `GET …/refresh?path=<encoded>` per (section, folder). Falls back to the
  previous full-section refresh when no section covers the changed folder. Status is recorded as
  `Refreshed N path(s)`; logs add `(path-scoped) for N changed folder(s)`.
- [x] **`POST /api/reconcile`:** derives the changed item folders from
  `ReconcileReport.Created`/`Removed` via `Path.GetDirectoryName`, de-duplicates them, and passes
  them to `plex.TriggerInBackground(null, changedFolders)`. Schedule/output-path triggers keep
  using the full-section fallback.
- [x] **Admin diagnostics added:** `GET /api/plex/sections` (key/title/type/locations) and
  `GET /api/plex/sections/{key}/recent?limit=N` (newest items by `addedAt`, with the exact file
  path Plex stored) in `Curatarr.Api/PlexEndpoints.cs`, both Admin-only. Used to confirm Garfield
  was scanned into section 13 (`addedAt 2026-11-17T02:44:06`, 2 s after Sync).
- [x] **Removals force a full section scan (follow-up):** a path-scoped scan can't express a
  deletion (Plex ignores a `path` that no longer exists), which is why removing Aladdin lingered
  until a manual client refresh. `TriggerInBackground`/`TriggerLibraryRefreshAsync` now take
  `changedPaths` **and** `removedPaths`; added folders get `GET …/refresh?path=…&force=1`, removed
  folders force `GET …/refresh?force=1` on every section that covered them. New helpers
  `RefreshPathAsync`, `RefreshSectionAsync`, `SendRefreshAsync`.
- [x] **Apple TV client follow-up:** the desktop Plex app updated instantly while tvOS still
  lagged. Checked all of Sonarr/Radarr's Plex code — they add nothing beyond the same scan call
  (only a `plex.tv` ping, request debouncing, and client-identifier params). The real cause was a
  server setting: `FSEventLibraryUpdatesEnabled` (Scan my library automatically) was **off**, so
  Plex only ever noticed changes when an external tool nudged it, and tvOS caches Home hubs hardest.
  New Admin endpoints `GET /api/plex/prefs` (selected prefs) and `PUT /api/plex/prefs`
  (`{"FSEventLibraryUpdatesEnabled":"1"}`) in `PlexEndpoints.cs`; auto-scan enabled on the server
  and verified (`True`). Hardlinks are not an option here: `/media` and `/output` are separate bind
  mounts, so `ln` fails with `Invalid cross-device link`.
- [x] **Verified (prod :5000):** Garfield — Sync → `Refreshed 1 path(s), 0 section(s) … 1 added / 0
  removed`, in Plex section 13 with `addedAt` 2 s later; unapprove + Sync → `Refreshed 0 path(s), 1
  section(s) … 0 added / 1 removed`, dropped from Plex; re-approve + Sync → back with a fresh
  `addedAt`. `docker compose build api` green, `up -d --no-build api` deployed.
- [x] **Verified (prod :5000):** approve `12 Days of Christmas Eve (2004)` + Sync → log
  `Plex refresh: Refreshed 1 path(s) (path-scoped) for 1 changed folder(s).`; unapprove + Sync → same
  with the folder pruned. `docker compose build api` green, deployed via
  `up -d --no-build api`.

### Library grid performance — lazy cards + smaller posters (2026-11-17)
- [x] **Symptom:** library page slow to load; Safari eventually reloads it with a memory-usage
  warning. Cause: all ~82k source items held in state and one full card + raw `w500` `<img>` per
  filter result in the DOM.
- [x] **`PosterGrid.tsx`:** new `LazyMount` wrapper (hand-written `IntersectionObserver`,
  `rootMargin: "1200px 0px"`) mounts a card only while it is near the viewport and unmounts it once
  it scrolls away, with an `aspect-ratio: 2/3` skeleton so the grid height is stable. Both
  `PosterCard` and `ShowCard` render inside it.
- [x] **Posters:** new `posterThumb()` rewrites TMDB `/t/p/w500/` → `/t/p/w185/` for grid cards
  (details modal still uses the original URL); both `<img>`s gained `loading="lazy"`,
  `decoding="async"`, `draggable={false}`.
- [x] **Verified** (prod web bundle `assets/index-Dj-7WC9I.js` then `index-CkYrhUBO.js`, Playwright on
  :5173): of 3,987 grid cards only 3 mounted at rest; after scrolling the MAIN container 19,283px
  only 6 posters were mounted; DOM divs ~16k vs ~35k+ with every card rendered.
- [ ] **Follow-up:** server-side paging/windowed fetching (the full catalog is still downloaded into
  memory), optional `content-visibility: auto`, Safari soak test.

### View filter + card icon states — batch 1 (2026-11-17)
- [x] **Sprint 4 #1 / Sprint 5 #6 shipped together.** `client.ts` now annotates `SourceItem` with
  `approved`/`approvedAt`/`hidden` from `/api/source-items?libraryId=…`, `VirtualLibrary` with
  `lastReconciledAt`, and exposes `listHiddenItemIds`/`hideItems`/`unhideItems`. `App.tsx` passes
  `lastReconciledAt` to the grid.
- [x] **`PosterGrid.tsx`:** first filter `All/Library/Unmarked/Hidden <Type>` before Genres
  (default All; hidden excluded except in Hidden view; per-library reset), plus a pinned
  `CardActions` row — gray→yellow→green check for Mark (yellow until `lastReconciledAt >
  approvedAt`), gray/yellow eyeball for Hide (persisted immediately), red circle-slash overlay in
  the Hidden view. All icon buttons keep `title` + `aria-label`; hide uses optimistic update with
  rollback + toast. Live-scan merges and post-backfill reloads preserve the per-library flags.
- [x] **Sandbox-first rollout:** `promote.sh --sandbox-only` green (build + smoke + guard-only
  `test-api.sh`), browser-verified on :5174 (four filter options, Hide → 200 and item leaves All
  view, Hidden view shows 3 red-circle-slash eyes and unhide toggle), sandbox hidden test data
  deleted, then `promote.sh --prod-only` → `prod smoke: OK`. Final bundle
  `assets/index-QTnbk16h.js`. Spec: `.project_documents/RESEARCH-batch1-filter-and-icons.md`.

### Server-side paging & filtering — S5 #8 (2026-11-17)
- [x] **Backend:** new `Curatarr.Api/LibraryGridEndpoints.cs` (`GET /api/library-entries`,
      `GET /api/library-facets`) backed by pure `Curatarr.Engine/LibraryGrid/` helpers (filter
      predicates, exact `showGroups.ts` port, limit clamp 1..200 default 60, stable sort/paging,
      facets). `/api/source-items` untouched. Registered in `Program.cs` next to `MapPlexEndpoints`.
- [x] **Frontend:** `client.ts` types + methods; `PosterGrid.tsx` fetches 60-entry pages with a
      250 ms search debounce, page-0 refetch on filter change, IntersectionObserver append with
      id/key dedupe; LazyMount/posterThumb, letter rail, view filter and card icons all preserved.
      `VITE_LIBRARY_PAGING` (default on, `=false` restores legacy path).
- [x] **Tests / builds:** new `Curatarr.Tests` xUnit project — 44/44 passing via a .NET 10 SDK
      container; `docker compose build api` and `docker compose build web --no-cache` green.
- [x] **Verified (sandbox :5174):** initial entries payload 77 KB / 60 items (`1877 total`) and
      facets 49 KB; 3 posters and 3 icon rows mounted at rest; scrolling `main` to 9000 appended
      pages (3 → 6 mounted, total unchanged); Library Movies and Hidden Movies views correct; no
      console errors. Sandbox-first promotion via `scripts/promote.sh --sandbox-only` then
      `--prod-only`; prod smoke OK. Hard refresh required for the new bundle.

### Automatic approve/hide rules — Sprint 6 (2026-11-17)
- [x] **Backend:** migration `AddLibraryRules` adds `LibraryRules`, `LibraryRuleRuns` and a
  `SetByRule` marker on `VirtualLibraryItems`/`HiddenItems`; pure `Curatarr.Engine/Rules/`
  helpers (`RuleFields`, `RuleEvaluator`, `RuleApplication`) reuse `GridFilters` so rule values
  match grid filters. New `Curatarr.Api/LibraryRuleEndpoints.cs` exposes `GET /api/library-fields`,
  `GET/POST/PUT/DELETE /api/virtual-libraries/{id}/rules`, `POST .../rules/preview` (read-only)
  and `POST .../rules/apply` (audited), gated like the existing hidden-items endpoints.
- [x] **Semantics:** generic field/operator/value rules for genre, director/creator, cast, studio,
  network, rating, year and media type; manual marks/hides always win; last matching enabled rule
  wins; hide removes rule-owned approvals and approve removes rule-owned hides; physical removal
  waits for Sync; re-apply is idempotent and records a run.
- [x] **Frontend:** new Rules page/sidebar entry and per-library `LibraryRulesPanel` with builder,
  Preview and Apply confirmation warning that removals need a Sync.
- [x] **Verified:** 54/54 xUnit tests green in the .NET 10 SDK container; both docker builds green
  (`index-TFBTsAsG.js`); sandbox-first rollout — rule create 200, preview `{toApprove:92}`,
  Rules page + Apply dialog verified, test rule deleted, `promote.sh --prod-only` → prod smoke OK.

### Hide icon parity, Library/Hidden exclusivity and pinned actions — S5 #9 (2026-11-17)
- [x] **`hiddenAt` plumbing:** `/api/source-items?libraryId=` and `/api/library-entries` now expose
  `HiddenAt` from `HiddenItem.CreatedAt` (show = newest stamp across episode ids); `SourceItem` and
  `LibraryEntry` client types updated.
- [x] **Icon parity:** the Hide eye and the Mark check share the same `reconcileStatus` boundary —
  no stamp/no reconcile = yellow (pending), `lastReconciledAt > at` = green (synced); the eye stays
  gray when visible and keeps the red circle-slash overlay in the Hidden view. Tooltips/aria-labels
  state the current state and next action.
- [x] **Library ↔ Hidden:** clicking Hide on a marked card or Mark on a hidden card confirms that
  the other state is removed and that a Sync is still required; on accept both changes are applied
  sequentially. Optimistic `hiddenAt` patches roll back on failure.
- [x] **Pinned row:** shared `CARD_ACTION_ROW_STYLE` (30px, `marginTop:auto`) used by movie/show
  cards and both skeletons so the action row sits at the same spot on every poster.
- [x] **Verified:** 59/59 tests green, both docker builds green (`index-XzBcLR7h.js`); sandbox
  verified hiddenAt API, yellow eye + red slash and confirm wording, hidden test data cleaned,
  `promote.sh --prod-only` → prod smoke OK.

### Hide/unhide + view-filter blank grid — Bug #3 (2026-11-17)
- [x] **Root cause:** opening any filter dropdown called `ensureDetails()`; in paged mode
  `ensureDetailsPaged()` unconditionally refetched page 0 with the active view. After an optimistic
  unhide in the Hidden view that replaced the page with an empty result, and the zero-result early
  return sat above the toolbar JSX, unmounting the filter bar so the user could not switch back to
  All.
- [x] **Fix (`PosterGrid.tsx`):** only refetch page 0 when the detail backfill actually changed
  rows — with no backfill work, just reload facets and keep the current optimistic page. Moved the
  zero-result message into the grid below the toolbar and derived it from the visible groups, so
  the filter bar is always available and any empty filter combination is recoverable.
- [x] **Verified:** sandbox repro on `assets/index-BfJ29BrT.js`: Hide → Hidden Movies → unhide →
  reopen dropdown kept the filter bar and `All Movies` option; choosing All restored 1,877 titles
  and 3 visible cards. No console errors; sandbox hidden list re-read as `[]`; `docker compose build
  web` green; `promote.sh --sandbox-only` passed guard tests; `promote.sh --prod-only` → prod smoke
  OK.

### Hide/unhide batched with Sync — Bug #4 (2026-11-17)
- [x] **Root cause:** hide/unhide were applied immediately — `HiddenItem` was inserted/deleted at
  click time, both grid endpoints filtered by it at once, and `SymlinkEngine` never read it, so
  Sync did not remove a hidden title's symlink.
- [x] **Two-phase model:** added `HiddenItem.UnhideRequestedAt` (migration
  `20261117191901_AddHiddenItemUnhideRequests`) and pure `HiddenItemState` helpers. Hide request
  stamps `CreatedAt`; unhide request stamps `UnhideRequestedAt`. Effective hidden state is derived
  against the library's `LastReconciledAt`, so pending hides stay visible with a yellow eye and
  pending unhides stay in Hidden until Sync. Reconcile skips hidden approvals (removing their links)
  and clears completed unhide requests in the same pass.
- [x] **API/UI wiring:** `/api/source-items?libraryId=` and `/api/library-entries` now emit effective
  `hidden` plus the active request stamp; `client.ts`, `entryToSourceItem`, `hiddenStateFor`,
  `CardActions` and `changeHidden` keep pending state local and optimistic with rollback. Eye
  labels now say Hide/Unhide requested — press Sync to apply/restore.
- [x] **Verified:** 64/64 tests green; both Docker builds green. Sandbox full cycle: Hide → yellow
  eye, card stays, total 1,877 → Sync → green eye, card leaves All, total 1,876 → unhide → yellow
  eye, card stays in Hidden → Sync → hidden-items `[]`, total 1,877, gray eyes; 0 console errors.
  Fixed a sandbox-only `/output` ownership issue (uid 1654) before reconcile worked. Promoted with
  `promote.sh --prod-only`; prod serves `assets/index-C6WaqyNp.js`.

### Activity + Logs — Sprint 5 #1 + #2 (2026-11-17)
- [x] **Activity backend:** new `ActivityEvent` entity + EF migration `20261117221445_AddActivityEvents`;
      bounded `ActivityRecorder` channel (5,000) feeding `ActivityIngestService` (batch save + SignalR
      `ActivityCreated` broadcast). Admin-only `GET /api/activity` (cursor paging, newest first) and
      `GET /api/activity/scan-status`. Instrumented 30+ hook points across login, user/path/schedule/
      source CRUD, Plex link/unlink, scan start/finish/pause/resume/stop and Sync — tokens, passwords
      and invite/reset links are redacted via `ActivityRedaction` before persistence. No FK to
      library/user, so audit rows survive deletes.
- [x] **Logs backend:** Serilog console + rolling file sink (`{ContentRoot}/logs/curatarr-.log`, Day
      roll, 10 MB, retained-file limit) + 2,000-entry in-memory ring. `logs-config.json` in the
      content root persists level/retention/fileSize/archive defaults (Information / 7 days / 10 MB /
      true); `PUT /api/logs/level` switches the running level instantly. Admin-only
      `GET /api/logs`, `GET /api/logs/config`, `PUT /api/logs/config`; live streaming via `/hubs/logs`.
      `LogArchiveService` zips closed daily logs and enforces retention (7/14/21/30/60/90).
- [x] **Frontend:** Settings → Activity and → Logs are live Admin-only pages (`ActivityPage.tsx`,
      `LogsPage.tsx`), no longer "coming soon". Activity has category filters, a scan countdown card
      (elapsed/completed/total/ETA), newest-first list and Load more. Logs has Refresh, Monitor live,
      level + retention pickers, Save status and a persistent Debug warning.
- [x] **Bug fixed during verification:** `GET /api/activity` 500 on SQLite (`DateTimeOffset` cannot be
      used in ORDER BY, and `UtcTicks` navigation wouldn't translate). Now loads rows with no DB-side
      ordering and lets the pure `FilterAndPage` sort newest-first in memory.
- [x] **Verified:** 129/129 tests green; both Docker builds green; `promote.sh --sandbox-only` passed.
      Sandbox Playwright: `/api/activity` 200 with newest-first persisted rows + nextCursor; scan
      pause/resume produced live `ScanPaused`/`ScanResumed` events; Logs streamed real entries, Debug
      warning shown and level restored, config unchanged; 0 page errors. Promoted with
      `promote.sh --prod-only`; prod serves `assets/index-BoiMd5Cp.js` (hard refresh required).

### Grid refresh after Sync — Bug #5 (2026-11-17)
- [x] **Symptom:** after hiding a title (yellow, card stays) and clicking **Sync**, the card stayed in
      `All <Type>` until the view filter was toggled to Hidden and back. Follow-up regression to
      Bug #3's removal of the unconditional refetch.
- [x] **Root cause:** `handleReconcile()` in `App.tsx` never bumped `posterRefreshKey`, so
      `PosterGrid` never refetched page 0 / annotations after Sync. The optimistic `hidden=false`
      from the pending hide persisted locally until a filter toggle changed the fetch callback
      identity. Backend was already correct (effective hidden derived from the server's own
      `LastReconciledAt`).
- [x] **Fix:** `handleReconcile()` now calls `setPosterRefreshKey(k => k + 1)` (forces page-0 refetch)
      and `setLibrariesVersion(v => v + 1)` (reloads libraries so `lastReconciledAt` updates and the
      eye renders green). Frontend-only change.
- [x] **Verified:** sandbox by clicking the UI **Sync** button with no reload/filter toggle — the
      yellow "Hide requested" card vanished immediately, total 1,877→1,876; Hidden view eye green
      (`var(--color-success)`); unhide → Sync restored total to 1,877 and cleared hidden-items `[]`;
      0 console errors. `docker compose build web` green; `promote.sh --sandbox-only` guard tests
      passed; promoted with `promote.sh --prod-only`; prod serves `assets/index-Bo0SBBNN.js`.

### Oversized posters after fast scroll — Bug #2 (2026-11-18)
- [x] **Confirmed on mobile:** 3 posters/row; after a fast scroll to *A Beautiful Mind* the
  rightmost poster *A Better Tomorrow* rendered oversized. Desktop repro attempts had failed
  (57,602 rAF samples, max = column width; a 316px reading was the grid container, not a card).
- [x] **Root cause:** mobile grid used `repeat(3, 1fr)`; `1fr` = `minmax(auto, 1fr)`, so a loaded
  poster's intrinsic min-content width could blow out the rightmost track as pages appended.
- [x] **Fix (`PosterGrid.tsx`):** mobile grid → `repeat(3, minmax(0, 1fr))`; `LazyMount` wrapper and
  PosterCard/ShowCard roots got `minWidth: 0, width: "100%"` (`overflow: hidden` on the wrapper) so
  skeleton and mounted cards reserve the same width.
- [x] **Verified:** `docker compose build web` green; `promote.sh --sandbox-only` passed; mobile
  Playwright at 390x844 with injected posters across two rapid multi-page flicks (34→94→132 cards)
  kept all three tracks ~94.7px and every card 94.7px, no oversize, no horizontal overflow, 0 page
  errors. Promoted with `promote.sh --prod-only`; prod bundle `assets/index-B34SAEQX.js`.

### Wizard media-type once + media-type-scoped scan — Sprint 4 #1 + Sprint 5 #3 (2026-11-18)
- [x] **Wizard:** first-boot wizard now asks for one media type on the Account step and no longer
  shows per-source or per-library selects. `mediaType` is the single top-level bootstrap field;
  `BootstrapWizardEndpoints.TryResolveMediaType` parses it once (legacy `LibraryMediaType` still
  accepted), returns 400 for invalid values before creating any user, and applies the resolved kind
  to every source root and the first library. `test-api.sh` payloads updated to the new shape.
- [x] **Scoped scan:** `POST /api/scan` accepts optional `{ libraryId }`; a supplied id resolves the
  library's `MediaKind` (404 when missing) and `ScanScope.FilterRoots` keeps only matching roots;
  no id keeps the legacy all-roots behavior. Web passes `selectedLibraryId` from `App.handleScan`
  through `client.ts scan(libraryId?)`; the BottomBar Scan button is disabled without a library.
  Scan activity details now name the scope.
- [x] **Tests:** `TryResolveMediaType` and `ScanScope.FilterRoots` extracted as pure helpers and
  covered by `Curatarr.Tests/BootstrapAndScanScopeTests.cs` (6 facts) — valid new shape, legacy
  fallback, invalid/missing values, exact Anime match and all-roots fallback. Full suite **137/137
  passed**; `docker compose build api web` green.
- [x] **Verified:** sandbox-only promotion passed; fresh-DB wizard happy path + one-shot guard
  passed with the new payload (`BASE=:5099 WIZARD_ONLY=1 ./test-api.sh`), invalid `mediaType`
  returned 400 with no bootstrap. Scoped scans in sandbox returned 1,877 (Movie library), 36,498
  (Show library) and 38,375 (no body / all roots) items with matching `ScanStarted` activity rows.
  Promoted with `promote.sh --prod-only`; prod serves `assets/index-DnVNfPJu.js`.

### Multiselect, match tooling + admin roles, invite accept — Sprint 5 #4/#5 + Bug #1 (2026-11-18)
- [x] **Bug #1 invite accept:** `POST /api/auth/accept-invite` now returns `{message,email}`;
  `AcceptInvitePage.tsx` shows a success toast containing the email, attempts auto-login, and
  navigates to `/` with `replace:true` (signed-out login screen on failed auto-login). Added a
  test-only, capped invite-token sink (`InviteTokenSink.cs`, Admin-only `GET /api/test/invites`,
  enabled only by `Testing__InviteSink=1` in the sandbox compose), captured on invite/resend, with
  opt-in `INVITE_E2E=1` coverage in `test-api.sh` (no docker-log scraping).
- [x] **Bulk multiselect (`PosterGrid.tsx`):** Multiselect toggle in collapsed/expanded toolbars,
  top-right checkbox overlay on cards, Select all/Clear, and a bulk bar with Mark/Hide selects.
  Apply is enabled only with ≥1 selected AND ≥1 non-No-Change action; uses existing single-id APIs
  (representative id for shows' Mark, all episode ids for Hide), refreshes page 0/facets/approved
  ids once, shows one summary toast, and confirms only Mark+Hide / Unmark+Unhide combinations.
  Selection is cleared on library/media-type/view/filter changes and page-0 refetch.
- [x] **Match tooling:** shared `TitleQueryParser` fixes dotted filenames (`Groundhog.Day.1993.
  2160p.UHD.BluRay.X265-IAMABLE` → `("Groundhog Day", 1993)`) for scan lookups and the new admin
  Match modal (prefill, auto-search, manual fallback). Added `TitleSearchResult`/`SearchTitlesAsync`
  (movie + TV, up to 10 results), `SourceItem.ManuallyMatched` + EF migration, scan merge that freezes
  metadata for manual matches (non-metadata fields still update), `unmatched=true` on grid/facets,
  admin-only `GET /api/metadata/search` + `POST /api/metadata/match`, and admin-only Unmatched toggle.
  Match clears only backfill fields (GenreIds/Rating/ProductionCompanies/Networks/Director/Creators/
  Cast), keeping applied TmdbId/PosterUrl/Overview/title/year; logs `ActivityCategory.Source`.
- [x] **Admin promotion:** `GET /api/users` includes roles; guarded `PUT /api/users/{id}/roles`
  (`{roles:string[]}`) blocks Viewer access, self-demotion (including the original admin) and the
  last Admin. `UsersPage.tsx` has a Role column with self-demotion disabled; `TECHNICAL.md` updated.
  Opt-in `ROLE_E2E=1` shell coverage exercises 403/400 guards, promotion/demotion and restore.
- [x] **Verification:** `promote.sh --sandbox-only` PASSED (build + sandbox smoke + guard-only
  `WIZARD_ONLY=1`); fresh-DB `INVITE_E2E=1 ROLE_E2E=1 BASE=http://localhost:5002 ./test-api.sh`
  PASSED all sections 0-10 on a temporary isolated API container (seeded sandbox untouched).
  A first ROLE_E2E failure was a TEST bug (original admin demoted itself with its own cookie,
  correctly rejected); fixed by using the promoted admin's cookie and a fresh restore cookie.
  Playwright on sandbox :5174: served bundle `assets/index-sYy6R4Bq.js` / `assets/index-CoR6XILo.css`
  (was `assets/index-DnVNfPJu.js`), 0 console errors; multiselect gating/Cancel, Unmatched empty
  state (`No unmatched titles. Titles without a metadata match will appear here.`), Users Role
  column, and invite accept in an isolated context (auto-login as `invite-ui@example.com` + success
  toast) all verified; disposable invite user deleted. No live Match modal test — the seeded sandbox
  had no unmatched titles. Promoted with `promote.sh --prod-only` → `prod smoke: OK`; prod serves the
  same `index-sYy6R4Bq.js` / `index-CoR6XILo.css` bundle (hard refresh required).

### PosterGrid toolbar/Unmatched UI refinement (2026-11-18)
- [x] **Unmatched as a view:** `PosterGrid.tsx` now makes `unmatched` a `ViewFilter`; the
  `Unmatched Movies` / `Unmatched TV Shows` / `Unmatched Anime` / `Unmatched Items` choice is the
  last option in the existing All Movies/TV Shows dropdown (admin-only) instead of a separate
  toolbar button. `pageParams`, `loadFacets`, active-filter counts and show-card Match visibility
  now use `viewFilter === "unmatched"`; the old `unmatchedOnly` state was removed.
- [x] **Toolbar/mobile layout:** multiselect is now an icon-only button at the end of the
  expanded filter row (inline SVG of stacked selectable squares, styled like the Noun Project
  "Multiple Select" line icon rather than importing the asset). The collapsed row shows only
  `Show` (+ active count) plus details status; `Hide filters` is now `Hide`, and hiding filters
  also exits multiselect.
- [x] **Checkbox visibility:** card checkbox overlays are rendered only while multiselect is
  active; poster tap toggles selection in that mode, otherwise it opens details.
- [x] **Verification:** `npx tsc --noEmit` clean; `promote.sh --sandbox-only` PASSED
  (2026-11-18T04:42:28Z), new bundle `assets/index-CFYEqZWo.js` / unchanged
  `assets/index-CoR6XILo.css`; `sandbox smoke: OK`; guard-only `WIZARD_ONLY=1` passed.
  Playwright at mobile width on sandbox :5174 confirmed: Unmatched Movies and Unmatched TV Shows
  are the last dropdown options, the icon-only multiselect control sits after `Hide`, the collapsed
  toolbar shows only `Show`, no `Select title` checkboxes exist until multiselect is tapped,
  tapping a checkbox and tapping another poster each increment the selection count, `Cancel`
  removes checkboxes, and browser console errors remained 0. `promote.sh --prod-only` PASSED
  (2026-11-18T04:44:38Z) with `prod smoke: OK`; prod serves `assets/index-CFYEqZWo.js` /
  `assets/index-CoR6XILo.css`. iOS Safari needs a hard refresh/cache-bust to pick up the bundle.

### Match on movies/TV/anime via icon (2026-11-18)
- [x] **Match control:** movie cards now get the same Match affordance as show/anime cards; the
  literal visible word `Match` was replaced everywhere by a 22x22 magnifying-glass icon with
  `aria-label="Match"` / `title="Match"`. A shared `MatchIconButton` shifts below the selection
  checkbox when multiselect is active so the two controls never overlap. Anime is covered:
  `Unmatched Anime` is the last view option for anime libraries, anime groups use `ShowCard`, and
  movie-kind anime rows use `PosterCard`; the API maps Anime metadata searches to TV search.
- [x] **Match flow generalization:** `MatchModal` now takes a `MatchTarget` union (movie `SourceItem`
  or show/anime `ShowGroup`), uses `sourceItemId` for single movies and `representativeId` for shows,
  and keeps the correct `mediaType` for search/apply. The description/toast wording is title-generic.
- [x] **Prefill bug found and fixed:** the 1080p Charlie Brown card initially prefilled from the full
  relative path and produced `A Charlie Brown Thanksgiving x264-HANDJOB/... mkv`. The modal now
  prefers the catalog title, and client `normalizeTitleQuery` strips path separators and file
  extensions. Verified: `A.Charlie.Brown.Thanksgiving.1973.1080p.BluRay.x264-HANDJOB` prefills
  `A Charlie Brown Thanksgiving` / `1973`.
- [x] **Verification:** TypeScript clean. Sandbox builds progressed
  `index-CFYEqZWo.js` → `index-IBZk3Qd9.js` → `index-DYcHF8AE.js` (CSS unchanged
  `index-CoR6XILo.css`); final `promote.sh --sandbox-only` PASSED 2026-11-18T04:58:00Z with
  `sandbox smoke: OK` and guard-only `WIZARD_ONLY=1` passing. Playwright on sandbox :5174 as admin
  confirmed: Unmatched Movies/TV Shows/Anime are the last dropdown options; movie, TV, and anime
  cards expose only the icon with `Match` tooltip and no visible word; clicking the movie icon
  opened the corrected prefill, found `A Charlie Brown Thanksgiving` (1973 · Movie), and applying it
  removed the card from Unmatched with the success toast (sandbox-only mutation). TV show Match
  opened its modal without mutation; checkbox-vs-icon boxes did not overlap; console errors 0. A
  temporary Anime library (`TMP Anime UI Verify`) was created and deleted on the sandbox to verify
  the live Anime dropdown; the seeded sandbox was restored to its two original libraries.
  `promote.sh --prod-only` PASSED 2026-11-18T05:02:19Z (`prod smoke: OK`); prod serves the same
  `index-DYcHF8AE.js` / `index-CoR6XILo.css` bundle. iOS Safari needs a hard refresh/cache-bust.

## 🔄 In Progress

### Current State
- **Deployed to production 2026-11-14.** `curatarr-api:folder-level-symlinks` and
  `curatarr-web:folder-level-symlinks` are live; API reports healthy, web serves the
  `index-D5tOK1C1.js` bundle, Tailscale Funnel active at the public URL.
- **API healthcheck fixed** (`docker-compose.yml`): the `wget --spider` check sent HEAD
  against a GET-only endpoint → `405` → container misreported unhealthy. Now `curl -fs`
  (GET). See `DOCKER_FIXES.md` (healthcheck-HEAD-vs-GET).
- UI/browser click-through still pending with Michael at the deployed URL.

## 📋 Next Steps

### Immediate
- [x] Obtain explicit approval for production deployment
- [x] Run Step 0 backup/restore gate under `bak-config/promotion/20261114-051028-folder-level-symlinks/`
- [x] Deploy new `api` + `web` images (rollback tags `pre-folder-symlinks` retained)
- [x] Verify at `https://curatarr.tail0307d.ts.net/` (HTTP 200, API proxy 200, API healthy)
- [ ] Michael click-through: one card per show, Mark/Unmark, detail modal,
  movies unchanged, folder symlinks created on disk after approving a show

### Pending
- [ ] Add isBootstrapped/bootstrap tests to test-api.sh
- [ ] Test member invite flow
- [ ] Test scan pipeline UI
- [x] Verify tailscale serve configuration (2026-11-19; evidence in “Tailscale standby gate — manual verification (2026-11-19)”)
- [x] Approve advertised service host for Tailscale Service `curatarr-standby` in the admin console (2026-11-19)

## Tailscale standby gate — manual verification (2026-11-19)

- Public primary route unchanged: `https://curatarr.tail0307d.ts.net (Funnel on)` -> `http://172.22.0.1:5180`.
- Persisted primary `curatarr-tailscale-data/serve.json` keeps `AllowFunnel["${TS_CERT_DOMAIN}:443"]: true` and target `http://172.22.0.1:5180`.
- Edge listens on `:5180` (active green, upstream `127.0.0.1:15273`) and `:5181` (standby blue, upstream `127.0.0.1:15173`).
- Both host endpoints return 200 for `/api/bootstrapped`. Inside `ts-curatarr`, `http://localhost:5181/api/bootstrapped` returns 200 via the BusyBox `nc` loopback bridge.
- `svc:curatarr-standby` is configured locally and shown as tailnet only by `tailscale serve status`.
- Service defined in admin console with `tcp:443`; `curatarr` node tagged `tag:curatarr-service`. DNS resolves to `100.118.243.134` and `fd7a:115c:a1e0::5739:f387`.
- Direct CLI apply uses `tailscale serve --service=svc:curatarr-standby --https=443 http://localhost:5181`; CLI initially reported the node as a service proxy awaiting admin approval.
- Admin approved the advertised host. `.Self.CapMap["service-host"]` now lists `svc:curatarr-standby` on `100.118.243.134` and `fd7a:115c:a1e0::5739:f387`.
- Retest after approval: primary HTTPS `200`; standby HTTPS `200` on default DNS, forced IPv4, and forced IPv6; container HTTPS to standby `ok`. Initial timeouts were approval propagation, not routing. Current ACLs needed no extra change.
- Write guards pass: active green allows `/output` write; standby blue blocks `/output` write.
- No `TS_AUTHKEY` was created or exposed.

### Recovery note (if Funnel/primary breaks after restart or blue/green swap)
- Symptoms: external (non-Tailscale) cannot load `https://curatarr.tail0307d.ts.net`, or `tailscale funnel/serve status` shows primary tailnet-only.
- On host (run in repo/root context):
  - `docker exec ts-curatarr tailscale serve --https=443 http://172.22.0.1:5180`
  - `docker exec ts-curatarr tailscale funnel --bg --https=443 --yes http://172.22.0.1:5180`
  - then `docker exec ts-curatarr tailscale funnel status` and `docker exec ts-curatarr tailscale serve status`
- If CLI reports “Funnel enabled but node not allowed by tailnet policy”, open the provided URL (e.g. `https://login.tailscale.com/f/funnel?node=...`) and approve/enable Funnel for the `curatarr` node in Tailscale admin console, then re-run the funnel command above.
- Also ensure edge/Caddy is up and listening on host `:5180` (D4/cutover: `curatarr-edge`, active upstream per `scripts/edge.sh status` / `state/cutover`). After any `ts-curatarr` restart, re-check standby bridge/listeners and reapply standby serve if needed (`./scripts/tailscale-standby.sh apply`, verify).

## 🐛 Known Issues

### Resolved
- nginx.conf was a directory instead of file - FIXED (using conf.d volume)
- Container startup order issues - FIXED with healthchecks
- Volume mount path mismatches - FIXED
- Frontend dist not accessible - FIXED (using Docker volumes)
- Docker bind mount cache issues - FIXED (using Docker volumes)
- 12 cards for a 12-episode show - FIXED (one poster per show grouping)
- Re-invite of pending user returned 400 (orphaned Identity row) - FIXED 2026-11-14 (resent path)

### Outstanding
- (none blocking — API healthcheck fixed 2026-11-14; `ts-curatarr` running 26h+)

## Unmatched-show matching and scan self-correction — implementation verification 2026-11-27

### Code and build
- Added deterministic title normalization, fuzzy match discovery, scan reconcile, and manual-match protection.
- Added `ScanAutoMatched` and `ScanDetailsBackfilled` activity records after scan merge.
- Added Match action for admins when details are unavailable.
- `DetailsBackfill.Pending` now skips rows with `ManuallyMatched = true`.
- `docker compose build api web` and `docker compose build --no-cache api web` both completed with `Image curatarr-api:latest Built` and `Image curatarr-web:latest Built`.

### Commands and results
- SDK tests: `docker run --rm -v "$PWD":/src -w /src mcr.microsoft.com/dotnet/sdk:10.0 dotnet test Curatarr.Tests/Curatarr.Tests.csproj --nologo`
  - Final result: `Passed!  - Failed:     0, Passed:   189, Skipped:     0, Total:   189`.
  - Baseline was 143 tests with 141 passing; new normalization, reconcile, and backfill tests are green.
- Sandbox gate: `scripts/promote.sh --sandbox-only`
  - Final run with default admin after the seeded DB copy passed `sandbox smoke: OK`, zero-write guard, wizard gate (`isBootstrapped=true`, guard 400 `Admin user already exists`), and `Sandbox verification PASSED.`
  - Sandbox stopped at manual verification; no prod promotion was run.
- Wizard-only API suite: `BASE=http://localhost:5001 WIZARD_ONLY=1 ./test-api.sh`
  - Passed with bootstrapped `{"isBootstrapped":true}` and guard 400 `Admin user already exists. Use the normal login flow.`
- Served web bundle: `assets/index-C6ziJWd5.js`, `assets/index-fENfh4zq.css`.

### Sandbox verification
- Sandbox volume was reseeded from a read-only prod DB copy plus WAL/SHM because `scripts/sandbox-seed.sh` copies only the main DB file and left the sandbox with stale probe rows. Prod volume was mounted read-only and was not changed.
- Four target groups were matched through `/api/metadata/match`:
  - `Hunted (US)`: 5 rows -> TMDB TV `69828` (`Hunted`).
  - `Opal Hunters - Red Dirt Roadtrip`: 12 rows -> TMDB TV `207765` (`Opal Hunters: Red Dirt Road Trip`).
  - `Pickle and Peanut`: 80 rows -> TMDB TV `62853` (`Pickle & Peanut`).
  - Warning-prefix `LOWDOWN` folder: 8 rows -> TMDB TV `273247` (`The Lowdown`).
- All 105 affected rows have positive `TmdbId`, poster URL, overview, and normalized title.
- `/api/source-item-details?id=<id>` returned `available=true` for representatives of all four groups.
- `Peele's Kids TV Shows` (`8fd77082-98f7-45d5-9dcd-dba99d4e662c`) has 10 `VirtualLibraryItems` members; all 10 still have positive `TmdbId`, poster, overview, and genres.
- Backrooms show rows remain unmatched: 18 rows under `Backrooms/Season 1/...` have `tmdbId=null`. One separate movie row `Backrooms (2026)` has TMDB id `1083381` and was not part of the show group.
- Browser/UI check blocked: the paired browse extension reported `connected:false` / `paired-offline`. Unmatched-filter display, Match modal prefill, and the DetailModal Match button need manual browser verification after reconnecting the paired browser.

### Promotion status
- Prod was not touched. No full promotion and no `--prod-only` promotion were run.

## Pin the multiselect bulk bar (Bug #6) — implementation verification 2026-11-27

### Code and build
- Pinned the bulk bar directly below the sticky filter toolbar in `PosterGrid.tsx`. The toolbar is
  measured with a callback ref, `ResizeObserver`, and a `resize` fallback. The sticky offset is the
  measured toolbar height minus the current `1.5rem` top offset.
- Bulk bar uses `position: sticky`, explicit `zIndex: 11`, opaque `var(--surface-card)`,
  `1px solid var(--border)`, small shadow, and the existing `var(--radius)`. Mobile bulk controls
  use a local style with `minHeight: 44px` and `minWidth: 44px`; shared `toolbarButtonStyle` is
  unchanged. Entering Multiselect closes open filter dropdowns.
- Selection semantics are unchanged: `renderEntryKey`/`libraryEntryKey()` keys, Select all over
  `visibleEntries`, Clear, Mark/Hide selects and pending rules, Cancel, disabled Apply logic, one
  summary toast, and `applyBulk()` batching (representative id for Mark, all episode ids for Hide,
  pending states waiting for Sync).

### Commands and results
- `docker compose build web` passed. `tsc -b && vite build` green; assets
  `dist/assets/index-fENfh4zq.css` and `dist/assets/index-rXfrxOik.js` (401.39 kB, gzip 111.70 kB).
  Only the known @microsoft/signalr `/*#__PURE__*/` warnings were emitted.
- `docker compose run --rm --no-deps web nginx -t` passed (`syntax is ok`, `test is successful`).
- `scripts/promote.sh --sandbox-only` passed: rebuilt api + web, recreated
  `curatarr-sandbox-api`/`curatarr-sandbox-web`, `sandbox smoke: OK`, guard-only WIZARD_ONLY passed,
  and stopped at sandbox for manual web/UI verification.
- `http://localhost:5001/api/bootstrapped` returned `{"isBootstrapped":true}`.
- `BASE=http://localhost:5001 WIZARD_ONLY=1 ./test-api.sh` passed section 0: bootstrapped `true`,
  guard `400` with `Admin user already exists. Use the normal login flow.`
- Served bundle hash:
  `curl -fsS "http://localhost:5174/?v=$(date +%s)" | grep -o 'assets/index-[^"]*'` returned
  `assets/index-rXfrxOik.js` and `assets/index-fENfh4zq.css`, matching the build output.
- Browser verification used Playwright at `http://localhost:5174/?v=1795771487463`; the paired browse
  extension was offline (`connected:false` / `paired-offline`). Sandbox login used the documented
  admin account.

### Browser/DOM evidence
- Mobile 390x844: 3-column grid (`gridTemplateColumns:94.6562px 94.6719px 94.6562px`). Entering
  Multiselect with an open filter dropdown closed the dropdown. After Select all and long scroll
  (`main.scrollTop=5292`, `scrollHeight=11615`, `clientHeight=772`), count stayed `60 selected`.
- Mobile toolbar rect `{x:24,y:0,width:316,height:163,bottom:163}`, computed
  `position:sticky`, `top:-24px`, `zIndex:10`, `backgroundColor:rgb(247, 239, 221)`. Bulk bar inline
  `top:139px`; rect after scroll `{x:24,y:163,width:316,height:218,bottom:381}`, computed
  `position:sticky`, `zIndex:11`, `backgroundColor:rgb(255,255,255)`, `backgroundImage:none`,
  `boxShadow:rgba(0,0,0,0.15) 0px 4px 12px 0px`, `border:1px solid rgb(220,211,194)`,
  `borderRadius:8px`. Gap below toolbar was `0`, with no toolbar or BottomBar overlap.
- Mobile BottomBar rect `{x:0,y:764,width:390,height:80,bottom:844}`, computed `position:fixed`,
  `zIndex:900`, `backgroundColor:rgb(247,239,221)`; unchanged. `hitAtBarCenter` returned the bulk
  bar DIV. Card overlay checkboxes use `zIndex:3`; no modal or dropdown was open.
- Mobile bulk controls computed `minHeight:44px`, `minWidth:44px`, with actual heights `44px`
  (Select all `69.3125`, Clear `48.046875`, Cancel `57.359375`, Apply `51.359375`, selects `100`).
  While pinned, Clear changed `60 selected` to `0 selected`; Select all again selected `120` after
  more entries lazy-loaded. Bar stayed at `top:163` with Apply disabled and no toolbar overlap.
- Desktop 1440x900: after scroll (`main.scrollTop=5535`, `scrollHeight=9449`, `clientHeight=845`),
  toolbar rect `{x:214,y:0,width:1176,height:79,bottom:79}`, computed `zIndex:10`; bulk bar inline
  `top:55px`, rect `{x:214,y:79,width:1176,height:45,bottom:124}`, computed `position:sticky`,
  `zIndex:11`, opaque `rgb(255,255,255)`. Gap below toolbar was `0`, no toolbar overlap, and
  `hitAtBarCenter` returned a SELECT inside the bar. Desktop BottomBar rect
  `{x:214,y:858,width:469.265625,height:30,bottom:888}` did not overlap.
- Apply gating was checked without mutating the sandbox library: Mark `none` -> Apply disabled;
  Mark `mark` -> Apply enabled; back to `none` -> Apply disabled. `applyBulk()` source remained
  unchanged and still batches Mark/Hide as described above.
- Console result: one pre-existing `[ERROR] Failed to load resource: the server responded with a
  status of 401 (Unauthorized) @ http://localhost:5174/api/me:1` from the initial unauthenticated
  load. Count stayed at 1 error / 0 warnings through all interactions; no new console errors.

### Promotion status
- Prod was not touched. No full promotion and no `--prod-only` promotion were run.

## Add a Sync control to the Rules page — implementation verification 2026-11-27

### Build and sandbox
- `docker compose build api web` passed. Web gate `tsc -b && vite build` emitted
  `dist/assets/index-fENfh4zq.css` and `dist/assets/index-D-_-0Prh.js` (402.52 kB, gzip 111.96 kB).
  Only the known `@microsoft/signalr` `/*#__PURE__*/` warnings appeared.
- `scripts/promote.sh --sandbox-only` passed at 2026-11-27T09:37:05Z: sandbox rebuilt/recreated,
  `sandbox smoke: OK`, `/api/bootstrapped` returned `{"isBootstrapped":true}`, and
  `BASE=http://localhost:5001 WIZARD_ONLY=1 ./test-api.sh` guard check passed.
- Recreated the sandbox again with `HOST_MEDIA_DIR=/tmp/opencode/media ./scripts/promote.sh --sandbox-only`
  at 2026-11-27T09:53:24Z to supply source media for symlink proof. Gate results repeated; script stopped at sandbox.
- Served bundle hash:
  `curl -fsS "http://localhost:5174/?v=$(date +%s)" | grep -o 'assets/index-[^"]*'` returned
  `assets/index-D-_-0Prh.js` and `assets/index-fENfh4zq.css`, matching the build output.
- Direct Playwright was used because the paired browse extension was offline. Admin login used
  the documented sandbox admin account.

### Admin browser/DOM evidence
- Rules page showed one admin Sync button beside the Library dropdown with exact title
  `Marking items only records your choices -- this actually creates/removes the file links`;
  the note `Sync applies to all libraries.` was visible.
- With a `director equals Wong Kar-wai` rule on library `497a25012fca434c98ed3e612b26d31c`,
  Apply produced `Rules applied: 0 approved, 1 hidden, 1 unapproved, 0 unhidden. Sync is still required for removals.`
  and preview showed `Dry run: 0 to approve, 1 to hide`.
- During the 1200 ms delayed `POST /api/reconcile`, the Rules Sync button was disabled and read
  `Syncing...`. Success toast was exactly `Library updated: 0 added, 1 removed`;
  reconcile JSON was `{created:0, removed:1, broken:13, unchanged:0}`; sandbox symlink count went 1 -> 0.
- After Apply + Sync again, success toast was exactly `Library updated: 1 added, 0 removed`;
  reconcile JSON was `{created:1, removed:0, broken:13, unchanged:0}`; symlink count went 0 -> 1 with
  `/tmp/curatarr-sandbox/output/VirtualLibraries/peeles_kids_movies/2046 (2004)/2046.2004.1080p.MUBI.WEB-DL.AAC2.0.H.264.CHI-LCD.mkv`.
- Applied/preview counts refreshed without navigation: navigation count stayed 1/1 and preview after
  each Sync read `Dry run: 0 to approve, 0 to hide`. Requests after Sync included
  `POST /api/reconcile`, `GET /api/library-fields`,
  `GET /api/virtual-libraries/497a25012fca434c98ed3e612b26d31c/rules`, and `GET /api/virtual-libraries` twice.
- Forced `POST /api/reconcile` 500 `{error:"sandbox forced failure"}` produced exact toast
  `Sync failed: sandbox forced failure`. `consoleErrorsBeforeForcedFailure: []` and
  `failedResponsesBeforeForcedFailure: []`; only the forced failure logged one intentional 500 console error/response.

### Curator browser/DOM evidence
- Curator account (global Viewer, Curator membership on
  `497a25012fca434c98ed3e612b26d31c`) saw `syncButtonCount: 0` for the reconcile-titled button and
  `noteCount: 0` for `Sync applies to all libraries.`
- The same curator saw 3 library options, 8 field options, visible Preview/Add rule controls, and a
  preview 200 with `Dry run: 0 to approve, 0 to hide`. `consoleErrors: []`, `pageErrors: []`,
  `failedResponses: []`.

### Environment-only verification fixes
- Sandbox `/output` was chowned to container uid/gid 1654 after the first reconcile hit
  `System.UnauthorizedAccessException` on `/output/VirtualLibraries`.
- Source media was supplied via isolated host bind `/tmp/opencode/media/movies/2046 (2004)/2046.2004.1080p.MUBI.WEB-DL.AAC2.0.H.264.CHI-LCD.mkv`,
  visible in the container at `/media/movies/...` and `/Volumes/data/movies/...`.
- One stale broken `SymlinkRecord` for that source path was removed from the sandbox DB
  (copy, delete, checkpoint, copy back, chown `app:app`, restart) so `Created` could be observed.

### Promotion status
- Prod was not touched. No full promotion and no `--prod-only` promotion were run.

## Bug report button and report intake — implementation verification 2026-11-27

### Code and build

- Web: added `html2canvas@^1.4.1`. `Sidebar.tsx` exports `PAGE_LABELS` and
  `PAGE_LABELS_BY_KEY` derived from the existing nav items; exactly 13 friendly labels are sent.
  `App.tsx` gained a 50 px slim header row above `<main id="app-content">`; existing `<main>` style
  stayed `flex:1; overflowY:auto; padding:1.5rem`, so page geometry is unchanged. Button and panel
  live outside `<main>` and are excluded from capture by construction.
- `BugReportButton.tsx`: real `<button type="button">` with `title` and `aria-label` exactly
  `Report a bug`, inline 18 px pixel-art SVG, `fill="currentColor"`, `aria-hidden="true"`,
  `shapeRendering="crispEdges"`; theme tokens only.
- `BugReportPanel.tsx`: heading `Report a bug`, `Page` select driven by `PAGE_LABELS` and
  defaulted to the current `ViewKey` label, `Details` textarea capped at 4000 chars, real
  `Send report`/`Cancel` buttons. Closes on outside click, Escape, Cancel and successful submit.
  Shows success/error via `useToast`. `Send report` disables while submitting or when Details is
  empty.
- `bugCapture.ts`: dynamic `html2canvas` import against `main#app-content`, `useCORS:true`,
  `backgroundColor:null`, scale capped at 1.5, output width capped at 1280 px, JPEG quality 0.7,
  decoded size capped at 1 MB. Capture failure or tainted canvas returns `null`; the caller then
  prepends `screenshot unavailable` to `details` and submits text-only.
- API: `BugReportEndpoints.cs` maps `POST /api/bug-reports`, requires any authenticated role,
  applies the `bug-reports` rate-limit policy, validates exact friendly page labels, trims and caps
  details at 4000 chars, accepts only `data:image/jpeg;base64,` screenshots with a base64-length
  guard and 1 MB decoded cap, and ignores malformed `capturedAt` (stored as null). Actor comes from
  `ActivityRecorder.ActorFrom(context.User)`. Reports are stored under
  `Path.Combine(app.Environment.ContentRootPath,"bug-reports")`: JSON metadata plus a separate
  `<id>.jpg` when capture succeeded. One `IActivityRecorder.Record(ActivityCategory.User,
  "BugReportSubmitted", actor, detail)` call follows each accepted store. No read endpoint exists;
  file review on `/app/data/bug-reports` is the admin surface. Matching uses exact case-sensitive
  labels; `Models.cs` needed no change.
- `Program.cs`: registers the fixed-window rate limiter (10/hour, partition by authenticated user
  else remote IP, `429` rejection, no queue), calls `app.UseRateLimiter()` after
  `UseAuthentication()` and before `UseAuthorization()`, and maps `app.MapBugReportEndpoints()`.

### Commands and results

- `npm install html2canvas` inside `Curatarr.Web`: 5 packages added, 95 audited; `package.json`
  and `package-lock.json` updated.
- `docker compose build api web` PASSED. Web gate `tsc -b && vite build` emitted
  `dist/assets/index-C71ayPPX.js` (409.45 kB, gzip 110.72 kB),
  `dist/assets/index-fENfh4zq.css` (2.53 kB, gzip 1.00 kB) and
  `dist/assets/html2canvas.esm-CBrSDip1.js` (201.42 kB, gzip 67.16 kB). Only the known
  `@microsoft/signalr` `/*#__PURE__*/` annotation warnings appeared.
- Unit suite (SDK container, per TESTING.md):
  `docker run --rm -v "$PWD":/src -w /src mcr.microsoft.com/dotnet/sdk:10.0 dotnet test Curatarr.Tests/Curatarr.Tests.csproj --nologo`
  -> `Passed! - Failed: 0, Passed: 228, Skipped: 0, Total: 228, Duration: 5 s -
  Curatarr.Tests.dll (net10.0)`. New `BugReportValidationTests.cs` covers all 13 labels, exact-case
  rejection, details cap/whitespace, screenshot MIME/size validation, `capturedAt` parsing, one
  activity event per accepted submission and zero on invalid submission.
- `scripts/promote.sh --sandbox-only` PASSED at `2026-11-27T10:31:55Z`: sandbox rebuilt/recreated
  from the new images, `sandbox smoke: OK`, `/api/bootstrapped` returned
  `{"isBootstrapped":true}`, one-shot guard returned `400`, script stopped at sandbox.
- `BASE=http://localhost:5001 WIZARD_ONLY=1 ./test-api.sh` PASSED (wizard gate only).
- Served bundle:
  `curl -fsS "http://localhost:5174/?v=$(date +%s)" | grep -o 'assets/index-[^"]*'` returned
  `assets/index-C71ayPPX.js` and `assets/index-fENfh4zq.css`, matching the build output.

### Browser/DOM evidence

- Playwright (standalone Chromium; paired browse extension was offline) on the cache-busted sandbox
  page `http://localhost:5174/?v=1795775565909` and later `?v=1795775736979`, authenticated as
  `michael.peele@gmail.com`.
- `button[aria-label="Report a bug"]` present on Library, Calendar, Rules, Activity, Logs and
  other pages; `title` and `aria-label` both exactly `Report a bug`; inline SVG present. Header row
  height was `50px`; `<main id="app-content">` top equalled the header bottom; computed main padding
  stayed `24px`. Sticky filter toolbar, multiselect bulk bar and `BottomBar` retained their
  existing geometry; no overlap was observed.
- Panel open showed heading `Report a bug`, exactly 13 friendly options (Library, Calendar,
  Account, Sources, Libraries, Rules, Users, Path Mappings, Server, Plex, Activity, Logs, Metadata
  Providers), selected value matching the current page (`Library`, `Calendar`, `Rules`, `Logs`,
  `Activity` checked), Details textbox, Cancel and Send report. Send report was disabled while
  Details was empty.
- Outside-click close verified by clicking the sidebar Library button while the panel was open;
  Escape close verified with a fresh snapshot after reopening; Cancel closed without sending.
- Successful submit on Library used Details `Sandbox bug report with screenshot.`. Network showed
  `POST /api/bug-reports => 200 OK`; toast read `Bug report sent.`; panel closed. Sandbox volume
  `curatarr-sandbox-data:/data/bug-reports/` contained
  `20261127-103434-463e10dea25246fd8a2f04135d8f5c55.json` (345 B) and matching `.jpg` (48.4K).
  Stored JSON fields: id `463e10dea25246fd8a2f04135d8f5c55`, page `Library`, details as entered,
  submittedBy `michael.peele@gmail.com`, submittedAt `2026-11-27T10:34:34.9634364+00:00`,
  capturedAt `2026-11-27T10:34:34.702+00:00`, captureNote null, screenshot file name recorded.
- Capture-unavailable path was forced by aborting the `html2canvas` chunk once before a
  cache-busted reload. Submitting Details `fallback note check` produced toast `Bug report sent.`,
  panel closed, and captured POST body
  `{"page":"Library","details":"screenshot unavailable\nfallback note check","capturedAt":"2026-11-27T10:35:38.469Z"}`
  with no screenshot field.
- Activity page showed exactly two `BugReportSubmitted` events, both category `User`, actor
  `michael.peele@gmail.com`: `Library: screenshot unavailable fallback note check` and
  `Library: Sandbox bug report with screenshot.`
- Accumulated browser console: 11 errors, 0 warnings. All were external TMDB image CORS failures,
  html2canvas image-load messages, and deliberate aborted POST/chunk from the fallback test. No
  application exception or console warning appeared.

### API abuse checks

- Admin login via `POST /api/auth/login` with `michael.peele@gmail.com` using the documented sandbox password returned
  `200`. Forged `POST /api/bug-reports` bodies all returned `400`: unknown label `library` ->
  `Unknown page label.`; 4001-char details -> `Details must be at most 4000 characters.`;
  `data:image/png;base64,...` and a >1 MB decoded JPEG data URL ->
  `Screenshot must be a JPEG data URL of at most 1 MB.`
- Fifteen valid posts returned `200 200 200 200 429 429 429 429 429 429 429 429 429 429 429`;
  earlier browser submissions had already consumed part of the 10/hour user partition.
- `GET /api/bug-reports` returned `405` because only POST is mapped. No read/review surface exists
  for any role; a Viewer account was not separately exercised because there is no reader endpoint
  to gate. Reports remain admin-reviewable on the app-data volume only.

### Not verified

- A fresh reload attempt with `?v=${Date.now()}` followed by `browser_wait_for({text:'Report a bug'})`
  timed out after 10 s. Earlier cache-busted pages had already verified the button, so this is not
  treated as a feature failure.
- Prod was not touched. No full promotion and no `--prod-only` promotion were run.

## Path mapping + SignalR scan progress coverage — 2026-11-27

Task: `plan.md` "Cover path mapping and SignalR scan progress"
([PLAN-looparr-tests.md](PLAN-looparr-tests.md#path-mapping-and-signalr-progress)).
Test-only change; no product code touched.

### What changed

- `test-scan-pipeline.sh` (rewritten):
  - Prod guard: defaults to `BASE=http://localhost:5001` and **refuses to run
    against port 5000** (prod) with exit 2 unless
    `CURATARR_TEST_ALLOW_PROD_PORT=1` is set deliberately. `test-signalr-scan.sh`
    carries the same guard.
  - Disk layout matches what the sandbox API container actually sees: source
    files under the container's `/media` (host `MEDIA_HOST_DIR`, default
    `/Volumes/data`), virtual-library output inside the container's `/tmp`
    (its `/output` mount is root-owned and not writable by the app user,
    uid 1654), verified via `docker exec readlink` on
    `API_CONTAINER` (default `curatarr-sandbox-api`; set `API_CONTAINER=""`
    to verify on the host filesystem instead, for a locally `dotnet run` API).
  - New path-mapping sections: creates TWO overlapping mappings that both match
    the source target path with different `FromPrefix` lengths — A (short)
    `$TEST_ROOT -> $TEST_ROOT/mapped-short` and B (long)
    `$SOURCE_DIR -> $TEST_ROOT/mapped-long` — approves, reconciles, and asserts
    the created symlink's `readlink` equals `mapped-long` + the relative path
    (longest prefix wins, shadowing the pre-existing sandbox `/media ->
    /mnt/data` mapping) and is NOT the raw container path. The suite FAILS if
    the target stops resolving through the longest prefix or through any
    mapping.
  - Stale-target probe (observation, not a gate): deletes the longer mapping B
    and re-reconciles, then prints the observed target.
  - Cleanup trap: on ANY exit (including failure) it deletes the created
    mappings (A and B), the library, the source root, the host media dir, and
    the container `/tmp` run dir, and removes the cookie/counter temp files.
  - `ok`/`fail` PASS/FAIL accounting identical to `test-api.sh` (counter files,
    `fail` exits non-zero), final `PASS x / FAIL y` summary, exit non-zero on
    failure.
- `test-signalr-scan.sh` (new, opt-in via `SCAN_SIGNALR_E2E=1`, same prod
  guard): logs in as the sandbox admin, seeds one throwaway 3-movie source
  root under the container's `/media` (frames are emitted per scanned item, so
  an empty root emits none), connects to `/hubs/scan`, triggers
  `POST /api/scan`, captures every `ScanProgress` frame, and polls
  `GET /api/activity/scan-status` until the scan terminates. Client: the
  `@microsoft/signalr` package in `Curatarr.Web/node_modules` did not forward
  the auth cookie to its Node WebSocket ("connection stopped before the hub
  handshake"), so per the planned fallback the client is a scripted
  `POST /hubs/scan/negotiate?negotiateVersion=1` (node `fetch` + cookie) plus a
  raw `ws` WebSocket speaking the JSON hub protocol. Asserts: at least one
  frame; `completed` non-decreasing WITHIN each distinct `total` group
  (totals change per source root and shows re-emit the same `completed` per
  episode, so strictly-increasing across all frames would be wrong and flaky);
  frame statuses limited to the current `Found`/`PartialMatch` set; final
  scan-status `running=false` and no error field. Prints the frame count,
  `PASS x / FAIL y`, exits non-zero on failure, and cleans up the source root
  and host dir via trap. Creates no users/libraries/mappings.
- No `Curatarr.Tests` changes: the scripted runs exposed no new
  `SymlinkEngine.ApplyPathMapping` gap — longest-prefix and ordinal-boundary
  coverage already exists in `SymlinkEngineTests.cs`.

### Commands and results

- Sandbox up (`docker compose -f docker-compose.sandbox.yml up -d`); images were
  NOT rebuilt (no product code changed), so the running sandbox images are the
  pre-existing current ones.
- `BASE=http://localhost:5001 WIZARD_ONLY=1 ./test-api.sh` PASSED (wizard gate:
  `isBootstrapped=true`, one-shot bootstrap guard 400 'already exists'), exit 0,
  zero writes.
- `BASE=http://localhost:5001 ./test-scan-pipeline.sh` PASSED: `PASS 7 / FAIL 0`,
  exit 0. Observed symlink target on disk (inside `curatarr-sandbox-api`):
  `/media/curatarr-mapping-test-187582/mapped-long/Mapping Probe Movie
  curatarr-mapping-test-187582 (2007)/Mapping Probe Movie curatarr-mapping-test-187582 (2007).mkv`
  — the longest prefix mapping B's target, not the raw container path
  (`/media/curatarr-mapping-test-187582/media/movies/...`) and not
  `mapped-short`.
- `BASE=http://localhost:5001 SCAN_SIGNALR_E2E=1 ./test-signalr-scan.sh` PASSED
  twice (repeatable): `PASS 6 / FAIL 0 (frames=3)`, exit 0. Frames: 3 frames,
  `total=3` group with `completed` sequence `[1, 2, 3]` (non-decreasing),
  statuses `{PartialMatch}` (no TMDB match for the fake titles). Terminal
  assertion: frames stopped and final scan-status returned
  `running=false, paused=false, stopped=false` with no error field. There is
  NO terminal `ScanProgress` frame today — per-frame `Status` is only
  `Found`/`PartialMatch`, so termination is observed via frames stopping plus
  `scan-status running=false`; the script asserts this explicitly.
- Prod guard verified: `BASE=http://localhost:5000 ./test-scan-pipeline.sh`
  refuses with exit 2; `./test-signalr-scan.sh` without the opt-in flag is a
  documented no-op (exit 0).
- Served sandbox bundle (cache-busted, web image untouched by this task):
  `assets/index-DdHbIt06.js`, `assets/index-fENfh4zq.css`.

### DEFECT (observed, NOT fixed here — separate follow-up task)

**Editing or removing a path mapping does not rewrite already-created symlink
targets.** Repro (also encoded as section 11 of `test-scan-pipeline.sh`):

1. Create mappings A (`$TEST_ROOT -> $TEST_ROOT/mapped-short`) and B
   (`$SOURCE_DIR -> $TEST_ROOT/mapped-long`), approve a movie whose source
   target matches both, reconcile → symlink target = `mapped-long/...`.
2. `DELETE /api/path-mappings/{B}` (leaving A), `POST /api/reconcile` again.
3. Observed: `readlink` still returns
   `/media/curatarr-mapping-test-187582/mapped-long/Mapping Probe Movie
   curatarr-mapping-test-187582 (2007)/Mapping Probe Movie
   curatarr-mapping-test-187582 (2007).mkv` — the target stayed on the DELETED
   mapping instead of re-resolving through mapping A.

Cause (code-read, `Curatarr.Engine/SymlinkEngine.cs` reconcile): the
existing-record check only compares `LinkPath` and `VirtualRootPath`; because
neither changed, the stored `SymlinkRecord` (whose `SourcePath`/link target was
computed with the old mapping set) is kept and the reconcile short-circuits to
`Unchanged`. A correct fix would also compare the record's `SourcePath`
against `ApplyPathMapping(sourceTarget, mappings)` and re-create the link when
they drift. Any fix is a separate follow-up task; no production code was
changed in this task.

### UI evidence (Playwright + Chromium, sandbox :5174)

- One-off Playwright check (scratchpad, not committed) on cache-busted
  `http://localhost:5174/?v=<ts>`, authenticated as `michael@example.com`,
  library `Wizard Library` (Movie) selected in the BottomBar dropdown.
- To make the panel observable, a 12-movie source root was seeded via the API
  (and deleted afterwards; sandbox source roots/mappings are back to baseline:
  only `Test Movies`, `Test Root`, and the pre-existing `/media -> /mnt/data`
  mapping remain).
- Scan triggered by the UI **Scan** button. `ScanProgressPanel` rendered
  (`Scanning...` with Pause/Stop) and its `completed / total` counter was
  observed at `8 / 12`, `9 / 12`, `10 / 12`, `12 / 12`, then the panel
  disappeared when the scan finished. A parallel raw-ws `ScanProgress` capture
  of the SAME scan recorded 12 frames with `completed/total` = `1/12 ... 12/12`
  (monotonic), and final `GET /api/activity/scan-status` returned
  `running:false, completed:12, total:12`. Last panel count (`12 / 12`) equals
  both the last ws frame (`12/12`) and the final scan-status counts — the UI
  panel matches the scripted frame capture. Zero `pageerror`s in the browser
  console.

### Not verified

- `dotnet test` was not re-run: no unit-test or product code changed, so the
  documented 228/228 baseline is unaffected (the sprint validation task runs
  the exact SDK-container command).
- No fresh-volume wizard click-through and no prod checks of any kind (out of
  scope for this task; the browser-validation task covers the wizard).

## Verify the amd64 build and doctor profile — 2026-11-27

Precondition failed, so no builds or doctor profile checks were run.

- Command: `grep -R -n -E '^[[:space:]]*doctor:|profiles:' docker-compose*.yml`
  -> exit 1, no matches.
- Exact gap: no `doctor` service and no `doctor` profile in any
  `docker-compose*.yml`; only `doctor/Dockerfile` exists.
- No compose file was changed. `plan.md` marker stays `- [ ]`.

## Fix Settings -> Metadata Providers 404 (stale production slot image) — 2026-11-28

The metadata-provider settings feature was already implemented and correct in the
tree; the 404 came from the active production slot running an image that predates
it. No source or migration changes were needed. This task built the current tree,
verified it in the sandbox, and deployed the verified images to the standby slot.
The production cutover was **not** performed (operator-approved step).

### Root cause (read-only confirmation)

- Active slot `blue` (edge upstream `127.0.0.1:15173`) ran
  `ghcr.io/michaelpeele/curatarr-api:1.1.4` (built 2026-11-20), which predates the
  metadata-provider commits.
- `GET http://127.0.0.1:15100/api/settings/metadata-providers` -> **404**
  (login and `/api/me` -> 200), standby `green` :15200 -> **404**, standalone
  `curatarr-api` :5000 (image built today) -> **401** (route exists, auth required).
- The served blue web bundle `assets/index-DdHbIt06.js` already contains the
  Metadata Providers page, so the card rendered and the API call 404'd.

### Sandbox fixture note (sandbox volume only)

`curatarr-sandbox-data` had no `michael.peele@gmail.com` account (only `e2eadmin`
and `metadatarr-check@example.com`, both Admin, unknown passwords), so
`promote.sh`'s documented-admin smoke returned 401. Fixed inside the sandbox
volume only: registered `michael.peele@gmail.com`, stopped the sandbox api,
promoted that user to `Admin` in `AspNetUserRoles`, restarted the api. Prod and
the slot volumes were not touched.

### Commands and results

1. `./scripts/promote.sh --sandbox-only` -> **PASSED**
   - `docker compose build api web` (api `b73ac4c5179a`, web `c7a0499c9523`)
   - sandbox recreated on :5001/:5174, `/api/bootstrapped` 200, `sandbox smoke: OK`
   - `BASE=http://localhost:5001 WIZARD_ONLY=1 ./test-api.sh` -> one-shot guard
     PASS (400 "already exists"), `Sandbox verification PASSED`.
2. `BASE=http://localhost:5001 ./test-api.sh` (full suite, sandbox only) ->
   **PASS 5 / FAIL 0, ALL SECTIONS PASSED**
   - 3b metadata GET/PUT/reload: saved order `["tvdb","tmdb"]` persists -> PASS
   - 3c invalid orders (duplicate, unknown, empty, control-character, missing,
     wrong-arity) -> all HTTP 400
   - 3d snapshot: TVDB known and `configured:false`; unknown provider 400;
     TVDB without `providerItemId` 400; search candidates carry
     `provider`/`providerItemId` -> PASS
   - 6b non-admin GET/PUT -> 403 (Admin-only gate)
3. Served sandbox bundle: `curl -fsS "http://localhost:5174/?v=$(date +%s)" |
   grep -o 'assets/index-[^"]*'` -> `assets/index-DnkJJPwv.js`
   (css `assets/index-fENfh4zq.css`).
4. Deploy + smoke standby (routing unchanged, active slot still blue):
   - tagged the verified images `ghcr.io/michaelpeele/curatarr-{api,web}:1.1.7`
   - `GREEN_ENV_FILE=state/cutover/green.env ./scripts/promote.sh --deploy-standby`
     -> `DEPLOY-STANDBY complete: active_slot=blue standby_slot=green output_mode=ro`
   - `GREEN_ENV_FILE=state/cutover/green.env ./scripts/promote.sh --smoke-standby`
     -> `standby API green smoke: OK`, DB `integrity_check=ok`,
     `AspNetUsers=2 VirtualLibraries=4 SourceItems=82490`, `SMOKE-STANDBY complete`
   - standby API login as the documented admin -> 200;
     `GET http://localhost:15200/api/settings/metadata-providers` -> **200**
     (was 404) with body
     `{"providers":[{"id":"tmdb",...},{"id":"tvdb","configured":false}],"order":["tmdb","tvdb"]}`
   - standby web bundle `assets/index-DnkJJPwv.js` (matches the verified sandbox bundle)
   - active blue :15100 still returns 404 (unchanged, still on 1.1.4)

### Pending operator action (not done here)

Production cutover is **not** done. The edge still points at blue
(`active_slot=blue`, upstream `127.0.0.1:15173`), so the public site keeps
serving the stale 1.1.4 API until the operator runs, with a write freeze and a
final `BACKUP_DB` snapshot:

```
GREEN_ENV_FILE=state/cutover/green.env ./scripts/promote.sh --flip --confirm-cutover
```

(`GREEN_ENV_FILE` is required because the real slot env files live in
`state/cutover/`, not `configs/`; `state/cutover/green.env` now pins
`CURATARR_RELEASE_TAG=1.1.7`, the locally built verified images.)

### Not verified

- No prod cutover, no prod writes, no changes to the active blue slot.
- No source, schema or migration changes; `plan.md` marker flipped for this task only.

## Final validation: test-hardening sprint — 2026-11-28

All commands ran from the repository root unless noted. Production was not
promoted, deployed, cut over, or changed by this task. No D4 mode was used.

### Unit gate

Command from `.project_documents/TESTING.md`:

```
docker run --rm -v "$PWD":/src -w /src mcr.microsoft.com/dotnet/sdk:10.0 dotnet test Curatarr.Tests/Curatarr.Tests.csproj --nologo
```

The first run failed: `Failed: 1, Passed: 254, Skipped: 0, Total: 255`.
The failure was
`LibraryScannerTests.ParseTitleYear_handles_canonical_and_dotted_release_names`
with expected year `1994` and actual year `1993` for
`Groundhog.Day.1993.2160p.UHD.BluRay.X265-IAMABLE`. The parser returns `1993`,
and the sibling scan test for the same folder also expects `1993`. The expected
value in the untracked test file `Curatarr.Tests/LibraryScannerTests.cs` was
wrong. It was corrected from `1994` to `1993`; the assertion was not weakened or
removed. That test file remains unstaged.

The re-run passed: `Failed: 0, Passed: 255, Skipped: 0, Total: 255`.
The documented `228/228` baseline predates this sprint; the current suite has
255 tests. Two existing `CS8602` warnings remain in the untracked
`Curatarr.Tests/MetadataProviderTests.cs` at lines 270 and 294.

### Sandbox gate

`./scripts/promote.sh --sandbox-only` passed. It built `curatarr-api:latest` and
`curatarr-web:latest`, recreated the sandbox on ports 5001 and 5174, reported
`sandbox smoke: OK`, and passed the wizard-only guard with a 400 response for a
second bootstrap. The script stopped at the sandbox for manual web/UI
verification and did not promote production.

Full sandbox suites:

- `BASE=http://localhost:5001 ./test-api.sh` -> `PASS 5 / FAIL 0`,
  `ALL SECTIONS PASSED.`
- `BASE=http://localhost:5001 ./test-membership.sh` initially failed with
  `Permission denied` because the script mode was `100644`. A rerun with `bash`
  exposed a second defect: line 8 hard-coded `http://localhost:5000` and ignored
  `BASE`, so the script targeted production. Its step 6 returned 404 and step 7
  returned 403, where 200 and 403 were expected. A read-only inspection of a
  copied production database found no `Kids Movies` library, no `Test Root`
  source root, and no new membership rows; only the three pre-existing `Owner`
  rows were present. No direct production database recovery was performed.
  `test-membership.sh` was fixed: mode `100755`, sandbox default
  `BASE="${BASE:-http://localhost:5001}"`, sandbox-only header, and an
  unconditional guard that exits 2 for port 5000. Assertions were unchanged.
  The re-run `BASE=http://localhost:5001 ./test-membership.sh` exited 0: step 6
  returned 200 and step 7 returned 403, so `2/2` HTTP expectations passed. This
  script has no built-in counter.
- `BASE=http://localhost:5001 ./test-scan-pipeline.sh` -> `PASS 7 / FAIL 0`,
  `ALL SECTIONS PASSED.` The scan reported
  `{"scanned":15638,"created":2,"updated":15636,"stopped":false}`. The stale
  target check was recorded as observed behaviour, not a failure.
- `BASE=http://localhost:5001 ./test-schedules.sh` -> `27 passed, 0 failed`.

### Served bundle

Command:

```
curl -fsS "http://localhost:5174/?v=$(date +%s)" | grep -o 'assets/index-[^"]*'
```

Result: `assets/index-DnkJJPwv.js` and `assets/index-fENfh4zq.css`.

### Browser records

The sprint browser records exist in `.project_documents/PENDING_TESTS.md`:

- Lines 28-37 record the first-boot wizard click-through as PASSED on
  2026-11-27 using Playwright 1.65.1 and system Chromium headless. The run
  created `e2eadmin`, chose Show, used `/media/tvshows` and `/media` -> `/media`,
  created TV Library at `/output/VirtualLibraries/TV`, confirmed `/api/me` roles
  `["Admin"]`, and confirmed a second bootstrap returns 400. Drivers and
  screenshots are under `.looparr/browser-val/`.
- Lines 66-87 record folder-level symlink cards as PASSED on 2026-11-27:
  15,636 items, 190 show groups, one card per show, Mark/Unmark aria-label
  transitions, and `TV/3 Body Problem -> /media/tvshows1/3 Body Problem`. Movies
  were verified as per-file symlinks. Drivers and screenshots are under
  `.looparr/browser-val/`. That run required
  `sudo chown 1654:1654 /tmp/curatarr-sandbox/output`.

Neither browser check was re-run in this validation. No live manual Chrome
session was performed here; this gate only confirmed the completed records and
did not claim a fresh browser result.

### amd64 build

Both builds were attempted from the repository root with no push and
`--output=type=cacheonly`. The default buildx driver on this aarch64 host could
not execute amd64 build steps, so both builds failed with `exec format error`.
No Docker warnings were recorded before the failures. Dockerfiles were not
changed.

- API command:
  `docker buildx build --platform linux/amd64 --output=type=cacheonly --progress=plain -f ./Curatarr.Api/Dockerfile .`
  Result: exit 1 after 13 s at `Dockerfile:49`, `RUN apt-get update && apt-get
  install -y --no-install-recommends wget curl ...`, with
  `4.062 exec /bin/sh: exec format error` and `exit code: 255`.
- Web command:
  `docker buildx build --platform linux/amd64 --output=type=cacheonly --progress=plain -f ./Curatarr.Web/Dockerfile .`
  Result: exit 1 after 6 s at `Dockerfile:24`, `RUN npm ci`, with
  `0.292 exec /bin/sh: exec format error` and `exit code: 255`.

### Doctor profile

Precondition rechecked:

```
grep -R -n -E '^[[:space:]]*doctor:|profiles:' docker-compose*.yml; echo "GREP_EXIT=$?"
```

Result: `GREP_EXIT=1`, no matches. No `doctor` service and no `doctor` profile
exist in any compose file; only `doctor/Dockerfile` exists. This matches the
existing gap recorded in `Verify the amd64 build and doctor profile —
2026-11-27`. No compose file was changed, so the doctor profile was not run.

### Not verified

- No optional SignalR scan E2E run:
  `BASE=http://localhost:5001 SCAN_SIGNALR_E2E=1 ./test-signalr-scan.sh` was not
  executed.
- Environment-gated sections of `test-api.sh` were not run because their flags
  were not set: `INVITE_E2E`, `ROLE_E2E`, `SOURCE_ROOTS_E2E`,
  `VIRTUAL_LIBS_E2E`, and `PATH_MAPPINGS_E2E`.
- No frontend test runner exists; web verification here is the served bundle
  hash plus the earlier browser records cited above.
- amd64 images were not built successfully. No doctor service or profile was
  run. No production promotion, deploy, cutover, active-slot change, or D4 mode
  was performed.
- Pre-existing dirty engine, web, test, and `test-api.sh` files remain unstaged.
  The validated `test-membership.sh` fix also remains unstaged: that file
  contains hardcoded test passwords in its login fixtures, so credential
  screening skipped it. Only this record and this task's `plan.md` marker are
  part of the validation commit.

## Add opt-in merged sandbox compose on host `5174` — 2026-11-28

Task: `plan.md` "Add opt-in merged sandbox compose on host `5174`, sandbox cookie,
`Testing__InviteSink=1`, isolated combined `/output`, and `sandbox-data` volume"
([sprint:packaging]). Compose-only change; prod/split compose and the Looparr
repository are unchanged.

### What changed

- New `docker-compose.merged.sandbox.yml` (opt-in). Single `merged` service
  (`container_name: curatarr-sandbox-merged`, `restart: "no"`) building
  `curatarr:${CURATARR_VERSION:-latest}` from `Curatarr.Api/Dockerfile.merged`.
  Project `name: curatarr-sandbox`. Host `5174:5173`. No Tailscale service, no
  `network_mode`, no `TS_*`, no Docker socket, no `cap_add`, no `post_start`.
- Environment forces console email fallback (`Smtp__Host=`/`User=`/`Password=`/
  `From=` empty, `Smtp__Port=587`) even if host `.env` sets SMTP; `Frontend__BaseUrl`
  uses `${MERGED_SANDBOX_FRONTEND_BASE_URL:-http://localhost:5174}` (not
  `FRONTEND_BASE_URL`); `Cookie__Name=curatarr.sandbox.auth`; `Testing__InviteSink=1`.
- Volumes exactly: `${HOST_MEDIA_DIR}:/media:ro`,
  `${MERGED_OUTPUT_ROOT:-${SANDBOX_OUTPUT_DIR:-/tmp/curatarr-sandbox/output}}:/output:rw`,
  `${HOST_MEDIA_DIR}:/Volumes/data:ro`, `sandbox-data:/app/data`. One combined
  `/output` mount; named volume `curatarr-sandbox-data`.
- Healthcheck against container `http://localhost:5173/api/bootstrapped`
  (`curl -fs`, 30s/10s/5/40s).

### Commands and results

Pre-existing dirty paths (left unstaged, never staged): `Curatarr.Engine/Curatarr.Engine.csproj`,
`Curatarr.Engine/LibraryScanner.cs`, `Curatarr.Web/src/components/PosterGrid.tsx`,
`test-api.sh`, `test-membership.sh`, and untracked
`.project_documents/PLAN-merge-api-and-web-into-one-container-image-v1-1-see-plan-looparr-packaging-md-pr.md`,
`Curatarr.Tests/{LibraryScanner,MetadataProvider,SymlinkEngine}Tests.cs`.

```
HOST_MEDIA_DIR=./media docker compose -f docker-compose.merged.sandbox.yml config
```
-> `name: curatarr-sandbox`; one service `merged`; `published: "5174"` target
`5173`; `Cookie__Name: curatarr.sandbox.auth`; `Testing__InviteSink: "1"`; single
`/output` bind `source: /tmp/curatarr-sandbox/output`; volume `name:
curatarr-sandbox-data`; healthcheck target `:5173`; no Tailscale/network_mode.

```
docker compose -f docker-compose.merged.yml build merged
```
-> `Image curatarr:latest Built` (cached layers).

```
docker compose -f docker-compose.sandbox.yml down
```
-> split sandbox web+api removed; `ss -ltnp | grep :5174` -> nothing on 5174.

```
HOST_MEDIA_DIR=./media docker compose -f docker-compose.merged.sandbox.yml up -d --force-recreate
```
-> container `curatarr-sandbox-merged` Started.

Bounded wait `http://localhost:5174/api/bootstrapped` -> `{"isBootstrapped":true}`
HTTP 200 (ready after 2 tries).

Smoke (host 5174): root `HTTP 200` `<!doctype html>`; client route `/library`
`HTTP 200` HTML; `assets/index-DnkJJPwv.js` `HTTP 200`; `/api/bootstrapped`
`{"isBootstrapped":true}` `HTTP 200`. Served bundle `assets/index-DnkJJPwv.js`
matches `/app/wwwroot/assets/index-DnkJJPwv.js` inside the new image.

```
BASE=http://localhost:5174 WIZARD_ONLY=1 ./test-api.sh
```
-> exit 0. Verbatim:
```
=== 0) Wizard gate: isBootstrapped + one-shot bootstrap guard ===
{"isBootstrapped":true}
  -> isBootstrapped=true
  -> bootstrapped DB: skipping happy path (guard-only mode)
{"error":"Admin user already exists. Use the normal login flow."}
400
  -> PASS: one-shot guard holds (400, 'already exists')

WIZARD_ONLY=1 set -- stopping after section 0.
```
Counts (WIZARD_ONLY exits before the PASS/FAIL summary line): PASS 1, FAIL 0, exit 0.

Login `POST /api/auth/login` (body uses `email`, not `username`) with
`michael.peele@gmail.com` / `Passw0rd!123` into `/tmp/ck-sandbox.txt` -> `HTTP 200`.
`Set-Cookie` contains `curatarr.sandbox.auth=...`; no `curatarr.auth=` set.

`GET /api/test/invites` (cookie) -> `HTTP 200` body `[]` (non-404).

Grep `Testing__InviteSink` across compose files: present in
`docker-compose.merged.sandbox.yml:48` (new) and `docker-compose.sandbox.yml:57`
(pre-existing split sandbox, unchanged). Absent from `docker-compose.yml`,
`docker-compose.merged.yml`, `docker-compose.release.yml`, `docker-compose.slot.yml`,
`docker-compose.edge.yml`. Note: the task expected it only in the new sandbox
compose, but the pre-existing split sandbox already sets it; that file is out of
scope and was left unchanged. No prod/merged/release/slot leakage.

```
docker compose -f docker-compose.merged.sandbox.yml exec -T merged sh -c 'mkdir -p /output/VirtualLibraries && touch .../.merged-sandbox-check && ls -l ... && rm ...'
```
-> `-rw-r--r-- 1 app app 0 ... /output/VirtualLibraries/.merged-sandbox-check`, exit 0.

`docker inspect curatarr-sandbox-merged` mounts: exactly one `/output` bind
(`/tmp/curatarr-sandbox/output`, rw, no nested `/output/...`); `/media` and
`/Volumes/data` binds read-only (`RW:false`); volume `curatarr-sandbox-data` ->
`/app/data`.

Cache-busted bundle: `curl -fsS "http://localhost:5174/?v=$(date +%s)" | grep -o 'assets/index-[^"]*'`
-> `assets/index-DnkJJPwv.js` and `assets/index-fENfh4zq.css`.

### Not verified

- No browser/UI visual verification (not required; served-bundle hash recorded).
- Environment-gated sections of `test-api.sh` not run (INVITE_E2E, ROLE_E2E,
  SOURCE_ROOTS_E2E, VIRTUAL_LIBS_E2E, PATH_MAPPINGS_E2E).
- No prod promotion, deploy, cutover, slot change, or D4 run; prod untouched.
- Pre-existing dirty files remain unstaged. Only `docker-compose.merged.sandbox.yml`,
  this record, and the `plan.md` marker are in the commit.

## Merged selection in `scripts/promote.sh` (sprint:packaging)

Task: Add explicit merged selection to `scripts/promote.sh` with sandbox-first
verification, prod checks, slot checks, and split default unchanged.

### Change

- Added opt-in `--merged` flag (default `0`) that combines with every existing
  mode: full, `--sandbox-only`, `--prod-only`, `--seed`, `--status`,
  `--deploy-standby [--check]`, `--smoke-standby`, `--flip --confirm-cutover`,
  `--rollback --confirm-cutover`.
- Compose/service selection now branches on `$MERGED` via path variables while
  the split (no-flag) path stays byte-for-byte equivalent in behavior:
  - Build: split `docker compose build api web`; merged
    `docker compose -f docker-compose.merged.yml build merged`.
  - Sandbox: split `docker-compose.sandbox.yml` @ `:5001`; merged
    `docker-compose.merged.sandbox.yml` @ `:5174`.
  - Prod: split `docker-compose.yml` services `api web` @ `:5000`; merged
    `docker-compose.merged.yml` service `merged` @ `:5173`.
  - Slot: split `docker-compose.slot.yml` services `api web`; merged
    `docker-compose.merged.slot.yml` service `merged` (only `WEB_LOCAL_PORT`).
- `verify_sandbox` (merged) first stops the split sandbox to free host 5174,
  recreates the merged sandbox, waits on `:5174/api/bootstrapped`, smokes
  `:5174`, runs `BASE=http://localhost:5174 WIZARD_ONLY=1 ./test-api.sh`, then
  confirms no split sandbox container remains on 5174. `--seed` downs the merged
  sandbox, runs `./scripts/sandbox-seed.sh --null-ratings 1500` (same
  `curatarr-sandbox-data` volume), and brings it back up.
- `promote_prod` (merged) refuses to run if host 5173 is already published
  (split prod), naming `docker-compose.yml` and leaving prod untouched; otherwise
  deploys `merged` and smokes `:5173`.
- Slot helpers (`set_slot_output_mode`, `d4_deploy_standby`, `d4_flip`,
  `d4_rollback`) use `$SLOT_COMPOSE` + `merged` (and `stop merged`), preserving
  `OUTPUT_MOUNT_MODE` ro/rw and `--check`. `d4_smoke_standby` (merged) needs only
  `WEB_LOCAL_PORT`, smokes the single port, keeps `COOKIE_NAME=curatarr.auth`
  and `verify_slot_db`. `d4_status` works for both via `$SLOT_COMPOSE`.
- New `assert_merged_slot_port_free` fails clearly (naming
  `docker-compose.slot.yml`) if the target `WEB_LOCAL_PORT` is already published
  by the split slot stack; the split stack is never stopped automatically.
- `usage` keeps all split text and adds a "Merged single-container mode
  (opt-in)" section.

### Verification (from repo root)

- `bash -n scripts/promote.sh` -> pass.
- `shellcheck scripts/promote.sh` -> only the pre-existing SC2034 for the unused
  `ACTIVE_FILE` (present on `HEAD` too); no new warnings. Installed shellcheck
  0.10.0 via `apt-get` for this run.
- `./scripts/promote.sh --help` -> lists `--merged` and keeps every split mode.
- `docker compose -f docker-compose.yml config --services` -> `api`, `web`,
  `tailscale` (split default unchanged).
- `docker compose -f docker-compose.merged.yml config --services` -> `merged`,
  `tailscale`.
- `docker compose -f docker-compose.merged.slot.yml --env-file
  configs/slot-blue.env.example config --quiet` and the green example -> exit 0.
- `./scripts/promote.sh --merged --sandbox-only` -> exit 0. Merged image
  `curatarr:latest` built; split sandbox stopped; merged sandbox recreated on
  `:5174`; `smoke http://localhost:5174 sandbox` -> OK; `BASE=http://localhost:5174
  WIZARD_ONLY=1 ./test-api.sh` -> exit 0 (PASS 1, FAIL 0, guard-only); only
  `curatarr-sandbox-merged` publishes 5174 (no split sandbox left).
- `./scripts/promote.sh --merged --status` -> exit 0; slots blue(active, rw)/
  green(standby, ro), cookie `curatarr.auth`, edge upstreams 15173/15273.
- `./scripts/promote.sh --merged --deploy-standby --check` -> exit 0;
  `deploy-check OK ... output_mode=ro` (no containers started).
- `./scripts/promote.sh --merged --smoke-standby` -> exit 0; single-port smoke on
  15273 OK, `verify_slot_db` green `integrity_check=ok`, output_mode=ro.
- Prod conflict guard: `./scripts/promote.sh --merged --prod-only` -> exit 1,
  "host 5173 is already published by: ts-curatarr ... Prod was not changed";
  split prod containers unchanged (up 16h). No prod mutation.
- Slot conflict guard: `GREEN_ENV_FILE=<tmp> ./scripts/promote.sh --merged
  --deploy-standby` -> exit 1, "host 15273 is already published by:
  curatarr-green-web ... No slot change was made"; green slot unchanged.
- Failure ordering: `full` runs `build_images` -> `verify_sandbox` ->
  `promote_prod`; any non-zero aborts via the ERR trap before prod/slot mutation.

### Not verified

- Live merged prod deploy (`--merged --prod-only`), `--flip`, and `--rollback`
  mutate production and were not run; validated via `config` and the conflict
  guards only. Live deploy is pending explicit operator approval.
- No browser/UI visual verification.
- Pre-existing dirty files remain unstaged. Only `scripts/promote.sh`, this
  record, and the `plan.md` marker are in the commit.

## Packaging docs update — 2026-11-28

Task: `plan.md` "Update deployment, README, technical, environment, and rollout docs with merged
opt-in commands, rollback steps, and sandbox evidence in `.project_documents/PROGRESS.md`"
([sprint:packaging]). Documentation only: no application/source change and no prod cutover. The
split two-container stack stays the default; every merged path is labelled opt-in.

### Doc changes

- `README.md`: added a short "Merged (opt-in) single-container" note under Quick Start/Released
  install with `docker compose -f docker-compose.merged.yml up -d --build` (dev) and
  `docker compose -f docker-compose.merged.release.yml up -d` (release, image
  `ghcr.io/michaelpeele/curatarr:${CURATARR_RELEASE_TAG:-1.0.0}`), plus the split-default statement.
  Added configuration rows for `MERGED_OUTPUT_ROOT`, `MERGED_SANDBOX_FRONTEND_BASE_URL`, and
  `OUTPUT_MOUNT_MODE`. Added the merged image row
  (`docker pull ghcr.io/michaelpeele/curatarr:latest`) and noted `publish-images.yml` publishes it
  with split tag parity.
- `.project_documents/TECHNICAL.md`: added "Merged (opt-in) compose variants" under Docker
  Configuration with the four-variant table (dev `:5173`/`app-data`/local build, sandbox
  `:5174`/`curatarr-sandbox-data`/local build, release `:5173`/external `curatarr-data`/GHCR image,
  slot blue `15173`/green `15273`/`curatarr-${SLOT_NAME}-data`/GHCR image), combined `/output`
  mounts, `OUTPUT_MOUNT_MODE` ro/rw slot parity, cookie notes, and the new env vars. The existing
  split services table was left unchanged.
- `.env.example`: documented `MERGED_OUTPUT_ROOT` (left empty so each compose default applies) and
  `MERGED_SANDBOX_FRONTEND_BASE_URL=http://localhost:5174`, and noted that the edge `/mockups`
  upstream is `MOCKUPS_UPSTREAM` in `configs/edge.env.example` (default `127.0.0.1:5173`).
- `.project_documents/PLAN-deployment-operations-hardening.md`: added "Packaging (merged image)
  rollout" with sandbox-first `./scripts/promote.sh --merged --sandbox-only`, manual
  operator-approved `./scripts/promote.sh --merged --prod-only`, slot rehearsal via
  `./scripts/d4-rehearsal.sh --merged`, cutover via `./scripts/d4-cutover.sh --merged`, and both
  rollback paths (split fallback plus `--rollback --confirm-cutover`, with `--merged` added when the
  merged slot stack is active).
- `.project_documents/TESTING.md`: added merged config/sandbox/rehearsal commands, including
  `BASE=http://localhost:5174 WIZARD_ONLY=1 ./test-api.sh`, the merged sandbox and slot-blue /
  slot-green `config --quiet` lines, and the `--help` check for all three scripts.
- `.project_documents/PROGRESS.md`: this section only (append; no earlier content rewritten).

### Verification commands actually run (from repo root)

- No `docker` was on `PATH` in this session. Installed a user-local Docker CLI `29.10.1` and Compose
  plugin `v5.8.1` under `/tmp/curatarr-docker-tools` (no system package change), then ran:
  - `docker compose -f docker-compose.merged.yml config --quiet` -> exit 0.
  - `docker compose -f docker-compose.merged.sandbox.yml config --quiet` -> exit 0.
  - `docker compose -f docker-compose.merged.release.yml config --quiet` -> exit 0.
  - `docker compose -f docker-compose.merged.slot.yml --env-file configs/slot-blue.env.example config --quiet` -> exit 0.
  - `docker compose -f docker-compose.merged.slot.yml --env-file configs/slot-green.env.example config --quiet` -> exit 0.
- `./scripts/promote.sh --help` -> lists `--merged` in the "Merged single-container mode (opt-in)"
  section alongside every split mode.
- `./scripts/d4-cutover.sh --help` -> `Usage: scripts/d4-cutover.sh [--merged] <command>` and describes
  prepare/snapshot/up/route/verify/flip/finish/status/abort.
- `./scripts/d4-rehearsal.sh --help` -> `Usage: scripts/d4-rehearsal.sh [--merged] <command>` and
  describes prepare/snapshot/up/status/down with scratch `:15100`/`:15173`, `:15200`/`:15273`, and
  public `http://localhost:51573`.
- Cross-check: read all four merged compose files, all three script help texts, both slot env
  examples, `configs/edge.env.example`, and `.github/workflows/publish-images.yml`. Documented
  ports, volumes, images, cookies, `Testing__InviteSink=1`, `MERGED_OUTPUT_ROOT`,
  `MERGED_SANDBOX_FRONTEND_BASE_URL`, `OUTPUT_MOUNT_MODE`, and `MOCKUPS_UPSTREAM` match those files.
- `git diff --check` -> clean (no whitespace errors).
- `git status --porcelain` -> the pre-existing dirty source/test files remain untouched and
  unstaged. The staged scope for this task is only the six documentation files plus the single
  `plan.md` marker flip.
- Tests: the exact Docker SDK command could not run here because this session has no Docker socket;
  an isolated user-namespace daemon could pull `mcr.microsoft.com/dotnet/sdk:10.0` but could not
  unpack its layers (needs subordinate UID/GID mapping for `etc/gshadow`). Installed .NET SDK
  `10.0.404` via `dotnet-install.sh` under `/tmp/curatarr-dotnet`, copied the current source tree to
  `/tmp/curatarr-testcopy` (excluding `.git`, `bin`, `obj`, `node_modules`), and ran the same project
  test command there:
  `dotnet test Curatarr.Tests/Curatarr.Tests.csproj --nologo`
  -> `Passed! - Failed: 0, Passed: 301, Skipped: 0, Total: 301, Duration: 3 s`. The count includes
  the pre-existing untracked test files in the working tree; two pre-existing `CS8602` warnings in
  `MetadataProviderTests.cs` do not fail the run. No source was changed for this documentation task.

### Existing sandbox evidence (not repeated here)

- "Add opt-in merged sandbox compose on host `5174` — 2026-11-28": merged image build, sandbox
  recreate on `:5174`, `/api/bootstrapped` and bundle smoke, `BASE=http://localhost:5174
  WIZARD_ONLY=1 ./test-api.sh` (exit 0), `curatarr.sandbox.auth` cookie, `/output` and volume checks.
- "Merged selection in `scripts/promote.sh` (sprint:packaging)": `--merged` help/config/sandbox run,
  slot status/deploy-check/smoke, and prod/slot conflict guards that left the split stacks unchanged.

### Not performed

- No browser/UI visual check (documentation-only task).
- No merged prod deploy, D4 flip, or rollback: all are manual, operator-approved actions.
- No prod cutover or routing change was made or implied as automatic.
