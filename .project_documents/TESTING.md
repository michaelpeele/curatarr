# Curatarr — Testing

Canonical description of how Curatarr is tested, and the rules every change (including looparr
tasks) follows. Build and promotion rules are in [`../../workflow.md`](../../workflow.md) — this doc
only covers tests.

- Existing test inventory and gaps: [`PENDING_TESTS.md`](./PENDING_TESTS.md)
- Per-task results belong in [`PROGRESS.md`](./PROGRESS.md)
- Execution queue: [`../plan.md`](../plan.md)

## Layers

| Layer | What it covers | Where | When |
|---|---|---|---|
| xUnit unit/integration | Pure Engine logic: grid filters/sort/grouping, library entry + facet queries, EF migrations, rules, schedules engine, logging, bootstrap payloads, scan scoping, activity redaction | `Curatarr.Tests/` (net10.0, xUnit) | Every change; looparr sprint validation |
| HTTP shell suites | Auth, invite, role/membership, wizard one-shot guard, scan pipeline, scheduling API | `test-api.sh`, `test-membership.sh`, `test-scan-pipeline.sh`, `test-schedules.sh` | Any API change; sandbox only |
| Sandbox gate | Build both images, recreate sandbox, smoke, wizard-only API run | `scripts/promote.sh --sandbox-only` | Every batch before prod |
| Browser checks | React UI behaviour, computed styles, request timing, console errors | Playwright/Chromium against sandbox `:5174` | Every UI change |
| Prod verification | Served bundle hashes, container health, public HTTP 200 | `scripts/promote.sh --prod-only` + cache-busted fetch | After approval only |

There is **no frontend test runner**. UI verification is a sandbox build plus a browser check; say
plainly in the report what was and was not looked at.

## Exact commands

No `dotnet` on the host. Run xUnit through the SDK container from the repo root:

```bash
docker run --rm -v "$PWD":/src -w /src mcr.microsoft.com/dotnet/sdk:10.0 \
  dotnet test Curatarr.Tests/Curatarr.Tests.csproj --nologo
```

Verified 2026-11-26: 143 tests, 141 passed, 2 failed (see *Current baseline* below). The command's
exit code is 1 while those two fail — do not pipe it through `head`/`tail` without `set -o pipefail`,
or the failure is hidden.

Verified 2026-11-29: 316 tests, 316 passed — adds multi-part rule groups (AND/OR), legacy
single-clause grouping, free-text value suggestions, and preview match counters.

Sandbox suites (never the full suite against prod — it creates users and libraries):

```bash
docker compose -f docker-compose.sandbox.yml up -d
BASE=http://localhost:5001 WIZARD_ONLY=1 ./test-api.sh   # gated, zero writes on a bootstrapped DB
BASE=http://localhost:5001 ./test-api.sh                 # full; sandbox only
BASE=http://localhost:5001 ./test-membership.sh
BASE=http://localhost:5001 ./test-scan-pipeline.sh
BASE=http://localhost:5001 ./test-schedules.sh
```

`scripts/promote.sh --sandbox-only` builds `api` + `web`, recreates the sandbox, waits for
`/api/bootstrapped`, smoke-checks, and runs `WIZARD_ONLY=1 ./test-api.sh`. `--seed` reseeds the
sandbox DB from prod first. `scripts/sandbox-seed.sh [--null-ratings N] [--no-salvage]` resets data.

### Merged (opt-in) verification commands

The merged single-container stack is opt-in; the split commands above remain the default. Host
`:5174` is shared with the split sandbox web container, so stop the split sandbox before starting
the merged sandbox. The merged sandbox serves API + SPA on one port and sets the
`curatarr.sandbox.auth` cookie.

```bash
# Compose validation (no daemon state changes)
docker compose -f docker-compose.merged.yml config --quiet
docker compose -f docker-compose.merged.sandbox.yml config --quiet
docker compose -f docker-compose.merged.release.yml config --quiet
docker compose -f docker-compose.merged.slot.yml --env-file configs/slot-blue.env.example config --quiet
docker compose -f docker-compose.merged.slot.yml --env-file configs/slot-green.env.example config --quiet

# Sandbox-first gate on merged :5174
docker compose -f docker-compose.sandbox.yml down
./scripts/promote.sh --merged --sandbox-only
BASE=http://localhost:5174 WIZARD_ONLY=1 ./test-api.sh

# Slot rehearsal (scratch :15100/:15173, :15200/:15273, public http://localhost:51573)
./scripts/d4-rehearsal.sh --merged up
./scripts/d4-rehearsal.sh --merged status
./scripts/d4-rehearsal.sh --merged down
```

`./scripts/promote.sh --help`, `./scripts/d4-cutover.sh --help`, and
`./scripts/d4-rehearsal.sh --help` all list `--merged`. Production promotion
(`./scripts/promote.sh --merged --prod-only`) and D4 flip/rollback are separate operator-approved
actions, never test steps; see
[`PLAN-deployment-operations-hardening.md`](PLAN-deployment-operations-hardening.md#packaging-merged-image-rollout)
and the evidence in [`PROGRESS.md`](PROGRESS.md#packaging-docs-update--2026-11-28).

Frontend bundle check without a browser:

```bash
docker compose build web            # Vite build inside the image; fails on TS errors
docker compose run --rm --no-deps web nginx -t
```

Then cache-bust the sandbox and confirm the served hash:

```bash
curl -fsS "http://localhost:5174/?v=$(date +%s)" | grep -o 'assets/index-[^"]*'
```

## Current baseline (2026-11-27)

`Curatarr.Tests`: **228/228 passing** (sprint:grid frontend validation). History: the two stale grid
expectations of 2026-11-26 were fixed by the baseline task (143/143), sprint:matching raised the
count to 175, and sprint:grid added 53 tests (bug-report validation, reconcile, title normalizer).
Any failure now is new — compare against a clean run of the exact command above rather than assuming
the task broke something.

## Rules for every task

1. **Tests move with the code.** A behaviour change updates the tests that describe it in the same
   task; new pure logic gets a new focused test. Do not delete coverage to get green, and do not
   weaken an assertion (no `Assert.True(true)`, no case-insensitive workaround hiding a real
   contract change) — fix the cause or record the decision in `PROGRESS.md`.
2. **Add, don't replace.** If a new assertion supersedes an old one, keep the old guarantee where it
   still applies (for example, keep the table/column checks when loosening a migration-name check).
3. **Brittle assertions are bugs.** Assert observable contracts, not incidental names/orderings:
   migration tests assert that all migrations applied and the expected tables/columns exist, not the
   exact filename of the newest migration.
4. **API changes need an HTTP test.** New or changed endpoints get a case in the matching shell suite
   (wizard, scan, schedules, or the general `test-api.sh` section). Role-sensitive endpoints assert
   the Admin/Curator/Viewer split.
5. **UI changes need a browser check.** Run against the sandbox and record what was inspected
   (element, computed style, request count/timing, console errors). Playwright screenshots are
   optional; DOM/computed-style checks are the norm here.
6. **Record the evidence.** In `PROGRESS.md` write the commands actually run, counts
   (`x/y passing`), the bundle hash served, and anything not verified. Never claim a browser or prod
   check that was not performed.
7. **Prod is untouched until approved.** Full `test-api.sh` and any seed script run against the
   sandbox only.

## looparr integration

- The project's sprint test command is the SDK-container `dotnet test` line above. It is the
  automated gate for `(validation: …)` tasks; it does **not** replace the sandbox or browser gates.
- Each sprint ends with a validation task. A failing validation means the sprint branch stays for
  review; fix in the shared tree and re-run rather than editing the test command.
- Looparr's Implement prompt commits tracked files it changed. Keep the working tree clean before a
  queue starts so task commits contain only that task's work.
- Because sprint mode is off (one shared source tree), builds and sandbox runs always read the live
  checkout — no per-task worktree produces images.

## Known limitations

- No frontend unit/component tests and no E2E runner in the repo; browser validation is manual
  Playwright against the sandbox.
- The host is aarch64 without a system Chromium; the browser checks rely on the installed Chrome and
  the sandbox URL. Where a check cannot run, hand it to the operator and say so.
- The full `test-api.sh` suite is destructive by design (creates users/libraries) and must never
  target prod.
- `Scripts/promote.sh` D4 modes change production routing; they are operator-approved steps, not
  test steps.
