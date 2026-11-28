# Curatarr plan

Execution queue for [looparr](../looparr). Looparr reads the **first unchecked item** here and runs
one isolated Seed → Analyze → Implement step for it, then checks the box after verification passes.
Long context lives in `.project_documents/`; this file stays short — one line per task, linked to
its context doc.

- Mandatory build/promotion workflow: [workflow.md](../workflow.md) — sandbox first, never raw
  `docker compose` for prod.
- Tests and per-task test rules: [.project_documents/TESTING.md](.project_documents/TESTING.md).
- Current state, history, and manual verification: [.project_documents/PROGRESS.md](.project_documents/PROGRESS.md).
- Backlog detail and closed/retired items: [.project_documents/ROADMAP.md](.project_documents/ROADMAP.md),
  [.project_documents/REMAINING-WORK-GROUPS.md](.project_documents/REMAINING-WORK-GROUPS.md),
  [.project_documents/PENDING_TESTS.md](.project_documents/PENDING_TESTS.md).

Task markers used below:

- `(plan)` — looparr runs its Plan questions + Plan write phases first; the item is replaced with
  the generated checklist tasks and a `PLAN-<slug>.md` context doc.
- `[sprint:<name>]` — grouping label (see the sprint sections). Sprint mode is **off** for this
  project: Curatarr has one shared source tree and every build reads it, so tasks must run in place,
  not in per-task worktrees.
- `(validation: <Type>) [<Type>] Validation [sprint:<name>]` — looparr's per-sprint test round. It
  runs `sprintTestCommand` (`dotnet test` in the .NET 10 SDK container) once every other task in the
  sprint is checked.

## Before the queue starts

- Commit or stash the current working tree. `git status` is dirty (library-grid search/article work,
  mockups, `nginx.conf`, `Caddyfile.template`, docs). Looparr's Implement step commits tracked files
  it changed, so a dirty tree bleeds unrelated work into task commits.
- Only one looparr project may work in this tree at a time (single shared source tree rule).
- Looparr writes `.looparr/` here for handoffs; it is gitignored.
- Prod promotion is **manual and user-approved**. A task ends after sandbox verification plus the
  checks in its context doc; the operator runs `scripts/promote.sh` (see TESTING.md).

## Sprint: test baseline — sprint:baseline

- [x] Add the same sources from Curatarr for TV shows (type is show on the UI in curatarr) to splitarr so I can try out processing when done.
- [x] When I open settings -> metadata providers it just shows a 404 error inside the box with the save button
- [x] Right Align settings text to match the rest of sidebar options
- [x] Restore the green xUnit baseline — see [PLAN-looparr-baseline.md](.project_documents/PLAN-looparr-baseline.md) [sprint:baseline]
- [x] (validation: Backend) [Backend] Validation [sprint:baseline]

## Sprint: metadata matching — sprint:matching

Order matters: the provider registry and settings come first, TVDB builds on it, and the scanner /
Match wiring consumes the finished chain.

- [x] Add provider registry and priority settings — see [PLAN-metadata-provider-priority-settings.md](.project_documents/PLAN-metadata-provider-priority-settings.md) [sprint:matching]
- [x] Add TVDB as a fallback metadata matcher — see [PLAN-tvdb-fallback-matcher.md](.project_documents/PLAN-tvdb-fallback-matcher.md) [sprint:matching]
- [x] Fix unmatched-show matching and scan self-correction — see [PLAN-unmatched-show-match-self-correction.md](.project_documents/PLAN-unmatched-show-match-self-correction.md) [sprint:matching]
- [x] (validation: Backend) [Backend] Validation [sprint:matching]

## Sprint: library grid and reporting UI — sprint:grid

- [x] Pin the multiselect bulk bar (Bug #6) — see [PLAN-looparr-grid.md](.project_documents/PLAN-looparr-grid.md#bug-6--multiselect-bulk-bar-scrolls-away) [sprint:grid]
- [x] Add a Sync control to the Rules page — see [PLAN-looparr-grid.md](.project_documents/PLAN-looparr-grid.md#rules-page-sync-control) [sprint:grid]
- [x] Ship the bug report button and report intake — see [PLAN-looparr-grid.md](.project_documents/PLAN-looparr-grid.md#bug-report-button) [sprint:grid]
- [x] (validation: Frontend) [Frontend] Validation [sprint:grid]

## Sprint: test hardening — sprint:tests

- [x] Add Engine unit tests for scanner, symlink engine, and metadata provider — see [PLAN-looparr-tests.md](.project_documents/PLAN-looparr-tests.md#engine-unit-tests) [sprint:tests]
- [x] Extend `test-api.sh` with endpoint-group and role coverage — see [PLAN-looparr-tests.md](.project_documents/PLAN-looparr-tests.md#api-and-role-coverage) [sprint:tests]
- [x] Cover path mapping and SignalR scan progress — see [PLAN-looparr-tests.md](.project_documents/PLAN-looparr-tests.md#path-mapping-and-signalr-progress) [sprint:tests]
- [x] Complete wizard and folder-symlink browser validation — see [PLAN-looparr-tests.md](.project_documents/PLAN-looparr-tests.md#browser-validation) [sprint:tests]
- [x] Verify the amd64 build and doctor profile — see [PLAN-looparr-tests.md](.project_documents/PLAN-looparr-tests.md#amd64-and-doctor) [sprint:tests]
- [x] (validation: Sprint) [Sprint] Validation [sprint:tests]

## Sprint: packaging — sprint:packaging

- [x] Add `SpaStaticFiles.cs` and map SPA static/default/fallback routes in `Curatarr.Api/Program.cs` without shadowing `/api/*`, `/hubs/*`, health, or Swagger [sprint:packaging]
- [x] Add `Curatarr.Api/Dockerfile.merged` with Node build, .NET publish, `wwwroot` copy, port `5173`, and `curatarr:${CURATARR_VERSION:-latest}` tag support [sprint:packaging]
- [x] Add static-file and fallback routing tests, including reserved-route exclusions and missing-asset `index.html` fallback [sprint:packaging]
- [x] Add opt-in merged dev compose with one service, port `5173`, combined `/output`, existing `app-data` volume, media mounts, and healthcheck [sprint:packaging]
- [x] Add opt-in merged sandbox compose on host `5174`, sandbox cookie, `Testing__InviteSink=1`, isolated combined `/output`, and `sandbox-data` volume [sprint:packaging]
- [x] Add opt-in merged release compose on host `5173`, GHCR `curatarr` image, existing `curatarr-data` volume, and combined `/output` [sprint:packaging]
- [x] Add opt-in merged slot compose for blue/green, host ports `15173`/`15273`, slot data volumes, cookie guard, and `OUTPUT_MOUNT_MODE` parity [sprint:packaging]
- [x] Add third `curatarr` GHCR image to `.github/workflows/publish-images.yml` with split tag parity and unchanged split publishing [sprint:packaging]
- [x] Add explicit merged selection to `scripts/promote.sh` with sandbox-first verification, prod checks, slot checks, and split default unchanged [sprint:packaging]
- [x] Add explicit merged selection to `scripts/d4-cutover.sh` and `scripts/d4-rehearsal.sh` with unchanged public ports, cookies, volumes, and verification semantics [sprint:packaging]
- [x] Snapshot the live active slot at flip time and reseed the standby from it so writes made after `snapshot` survive the cutover — see [PLAN-d4-flip-snapshot.md](.project_documents/PLAN-d4-flip-snapshot.md) [sprint:packaging]
- [x] Parameterize `/mockups` upstream in `configs/Caddyfile.template`, `scripts/edge.sh`, and `configs/edge.env.example` without changing public routes [sprint:packaging]
- [ ] Update deployment, README, technical, environment, and rollout docs with merged opt-in commands, rollback steps, and sandbox evidence in `.project_documents/PROGRESS.md` [sprint:packaging]
- [x] (validation: Sprint) [Sprint] Validation [sprint:packaging]

## Sprint: scale and security — sprint:scale

- [ ] Parallelize scanning across source roots — see [PLAN-looparr-scale.md](.project_documents/PLAN-looparr-scale.md#multi-root-scanning) [sprint:scale]
- [ ] Add API token auth for external clients — see [PLAN-looparr-scale.md](.project_documents/PLAN-looparr-scale.md#api-token-auth) [sprint:scale]
- [ ] Add outbound webhooks for scan and reconcile events — see [PLAN-looparr-scale.md](.project_documents/PLAN-looparr-scale.md#webhooks) [sprint:scale]
- [ ] Track watch/ignored state per library — see [PLAN-looparr-scale.md](.project_documents/PLAN-looparr-scale.md#watch-state) [sprint:scale]
- [ ] Make the database provider swappable (PostgreSQL) — see [PLAN-looparr-scale.md](.project_documents/PLAN-looparr-scale.md#postgresql) [sprint:scale]
- [ ] (plan) Plex/Jellyfin watch-state integration — see [PLAN-looparr-scale.md](.project_documents/PLAN-looparr-scale.md#plexjellyfin-integration) [sprint:scale]
- [ ] (validation: Backend) [Backend] Validation [sprint:scale]

## Sprint: onboarding and reach — sprint:onboarding

- [ ] Add branded invite and password-reset emails — see [PLAN-looparr-onboarding.md](.project_documents/PLAN-looparr-onboarding.md#email-templates) [sprint:onboarding]
- [ ] Add library suggestions from unwatched metadata — see [PLAN-looparr-onboarding.md](.project_documents/PLAN-looparr-onboarding.md#library-suggestions) [sprint:onboarding]
- [ ] Adopt the Splitarr compact Updates layout — see [PLAN-looparr-onboarding.md](.project_documents/PLAN-looparr-onboarding.md#updates-page) [sprint:onboarding]
- [ ] (plan) Add i18n scaffolding and a language switch — see [PLAN-looparr-onboarding.md](.project_documents/PLAN-looparr-onboarding.md#i18n) [sprint:onboarding]
- [ ] (validation: Sprint) [Sprint] Validation [sprint:onboarding]

## Sprint: frontend structure — sprint:refactor

- [ ] (plan) Restructure the web frontend with Atomic Design — see [PLAN-looparr-refactor.md](.project_documents/PLAN-looparr-refactor.md) [sprint:refactor]
- [x] (validation: Frontend) [Frontend] Validation [sprint:refactor]
- [ ] When I use the multi select tool, and select all it only selects what has been lazy loaded so I had to do about 20 pages of selects for R movies to hide. I would like select all to select all that the filter would match
- [ ] Selecting genre in rule should allow me select one or more genre names from the list rather than requiring me to go lookup an id

## Out of scope here

- MetaDatarr is a separate project with its own looparr card; it is not a Curatarr task.
- Retired/stale backlog lines (show-level metadata, TMDB enrichment polish, Calendar, Activity/Logs,
  "drift vs archived original") stay closed; see `.project_documents/ROADMAP.md`.
