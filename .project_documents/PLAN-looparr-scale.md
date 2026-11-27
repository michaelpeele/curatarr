# Sprint scale and security — multi-root, tokens, DB, webhooks, watch state

Status: ready for looparr execution. Sprint id `scale` (backend).

Ordering is deliberate: scanning and watch state produce the data, then automation (webhooks) and,
last, the riskiest data-path change (database provider). Tasks run one at a time.

Run the SDK-container `dotnet test` command from `TESTING.md` for each task; every task ends with the
sprint validation round.

## Multi-root scanning

**Current:** `Curatarr.Engine/LibraryScanner.cs` `ScanAsync(roots, …)` walks roots sequentially and
resets progress counters per root, so large libraries scan slowly and progress jumps.

**Scope:**

- Scan independent source roots with bounded concurrency (default 2–4, configurable, `1` = today's
  behaviour).
- One monotonic progress sequence across roots (`completed`/`total` never decreases); pause/stop
  (`ScanControlService`) still takes effect within a batch.
- Keep upserts global by stable id, keep the media-type-scoped scan contract from Sprint 5 #3, and
  keep per-root failure reporting rather than aborting the whole scan.
- Log per-root start/finish with counts; add an Activity detail naming the parallel width.

**Tests:** unit coverage for progress monotonicity and pause/stop handling with a fake scanner seam;
sandbox scan with two roots of the same media type showing a single progress run.

## API token auth

**Current:** only cookie auth exists; external tools use the admin cookie or nothing.

**Scope:**

- A `ApiToken` entity (name, hashed token, scopes/role, created/last-used/revoked) plus admin-only
  CRUD in Settings; the raw token is shown once and never again.
- `Authorization: Bearer <token>` accepted alongside cookies for `/api/*` (not for `/hubs/*` until a
  token-safe SignalR story exists), mapped to the token's role.
- Never log token values; redact in Activity/Logs.
- Rate-limit or lock out on repeated bad tokens.

**Tests:** xUnit for hashing/validation/role mapping and revocation; `test-api.sh` section for
create → use → revoke → 401, plus cookie auth still working.

## Webhooks

**Current:** none. Reconcile and scan events only become Activity rows.

**Scope:**

- Admin-managed subscriptions (URL, secret, event list: `scan.finished`, `reconcile.finished`,
  `library.approved` minimum) stored in the DB.
- HMAC-SHA256 signature header, JSON body with a stable event id and timestamp, bounded retry with
  backoff, and a delivery log (status, attempt count, last error) visible to admins.
- Fire-and-forget from the API process; a dead endpoint must never block scan or Sync.
- Allowlist URL schemes (`http`/`https`) and reject private/loopback targets by default with an
  explicit opt-in for the local network.

**Tests:** unit tests for signing, payload shape, retry/abort rules, and URL validation (use a local
stub server, not the internet); sandbox check that a Sync delivers one signed event.

## Watch state

**Current:** no per-library watched/ignored state; `HiddenItem` is library visibility, not viewing.

**Scope:**

- Model watched/ignored per source item per user (or per library where a single household user is
  the norm) with timestamps, additive to the schema.
- Expose it in the library grid as a filter facet and a card indicator, distinct from Mark/Hide.
- Keep it out of reconcile: watch state never creates or removes symlinks.
- Provide the read API the later Plex/Jellyfin integration consumes.

**Tests:** xUnit for the model/query and the facet; `test-api.sh` for set → list → clear; UI check
for the new filter and indicator.

## PostgreSQL

**Current:** SQLite only; the DB path is `/app/data/curatarr.db` with EF migrations and an
`EnsureCreated`/`MigrateAsync` startup path, plus raw `ALTER TABLE` history in old prod windows.

**Scope:**

- Provider selection by configuration (`Database__Provider=sqlite|postgres`, connection string),
  SQLite as the default so existing installs are untouched.
- A PostgreSQL migration path that applies the same model; verify the `LibraryRuleTests`-style
  migration contract on both providers.
- Document backup/restore for PostgreSQL and keep the SQLite runbook valid.
- Do not fold API token auth or other schema work into this task; it lands after those.

**Tests:** migration-apply test per provider (PostgreSQL via Testcontainers only if the project adds
that dependency — otherwise via a compose service in the sandbox and a documented verification
step), plus the existing query tests green on SQLite.

## Plex/Jellyfin integration

Depends on watch state. Run as a `(plan)` task once watch state is merged:

- Read watch state from Plex (and optionally Jellyfin) via the existing `PlexSettings` token, map it
  to Curatarr items, and record it without overwriting Curatarr's own state.
- Optional auto-reconcile trigger on library change events.
- Admin page for link/refresh settings, activity records for each sync, and no write access to the
  Plex library beyond the refresh calls already shipped.

## Out of scope

- No production deployment inside a task.
- No change to the existing approval/hide/Sync semantics beyond the additive watch-state filter.
