# Sprint tests — close the testing gaps

Status: ready for looparr execution. Sprint id `tests`.
Existing inventory: [`PENDING_TESTS.md`](./PENDING_TESTS.md). Rules and commands:
[`TESTING.md`](./TESTING.md).

Every task here adds coverage the project has been missing; none of them is allowed to weaken an
existing assertion. Sandbox URLs are `http://localhost:5001` (API) and `http://localhost:5174`
(web). Never run destructive suites against prod.

## Engine unit tests

**Target:** `Curatarr.Tests` (xUnit, net10.0) — no network, no Docker inside the test.

- `LibraryScanner` title parsing: `Title (Year)` folders, dotted release names
  (`Groundhog.Day.1993.2160p.UHD.BluRay.X265-IAMABLE` → `Groundhog Day`, 1993), quality/release
  token stripping, `SxxEyy` episode parsing, and the show-vs-movie root dispatch.
- `SymlinkEngine` path resolution: movie per-file links, show folder links flattened to the library
  root, `PathMapping` longest-prefix translation, collision-safe creation, stale-record pruning, and
  the `Broken` report path.
- `MetadataProvider` mapping: TMDB search/detail DTO → domain mapping, `TryParseYear`, image URL
  composition, and the `FakeMetadataProvider` empty/no-key behaviour.

Prefer pure helpers with an injected `HttpMessageHandler` or the existing fakes over booting hosts.
If a seam is missing (e.g. scanner needs an injectable provider), add the smallest seam rather than
testing through the API.

**Acceptance:** new tests fail if the behaviour regresses; suite stays fast (seconds, not minutes);
`dotnet test` green; no existing test removed.

## API and role coverage

Extend `test-api.sh` (sandbox only; full suite creates users and libraries) with clearly-labelled
sections for endpoints that currently have no HTTP coverage:

- Auth: register → login → `/api/me` → logout; 401 after logout.
- Invite: use the test-only token sink already added for `INVITE_E2E=1`; accept, replay returns 400.
- Source roots: create → list → duplicate 409 → delete.
- Virtual libraries: create → add member → approve/unapprove → reconcile report.
- Path mappings: create → list → delete, including the duplicate/trailing-slash normalisation rules.
- Roles: Viewer gets 403 on config + approve; Curator approves on its own library (200) and is
  rejected on another (403); Admin bypasses; role endpoint blocks self-demotion and last-admin
  demotion.

**Acceptance:** each new section prints PASS/FAIL through the existing `ok`/`fail` helpers and the
script exits non-zero on failure; a bootstrapped sandbox passes with `WIZARD_ONLY=1` (zero writes)
and with the new sections gated where they mutate data. Record the pass counts in `PROGRESS.md`.

## Path mapping and SignalR progress

- Path mapping correctness: create `FromPrefix → ToPrefix`, approve an item, reconcile, then verify
  the created symlink target resolves through the mapping (not the raw container path). Cover the
  longest-prefix rule with two overlapping mappings.
- SignalR scan progress: trigger `POST /api/scan` while subscribed to `/hubs/scan` and assert
  `ScanProgress` frames arrive with monotonically advancing `completed`/`total` and a terminal
  status; also confirm the UI progress panel renders the same counts.

**Acceptance:** the path-mapping case lives in `test-scan-pipeline.sh` (or a new section in
`test-api.sh`) and fails if prefix translation regresses; the SignalR check is scripted (`curl`
negotiate plus a small client) or documented as a repeatable browser check with the observed frame
counts.

## Browser validation

Two long-standing manual checks (`PENDING_TESTS.md`):

1. First-Boot Wizard full UI click-through: 4-step React flow on a fresh sandbox volume — account,
   single media type, sources, library — landing signed in as Admin, with the one-shot guard proven
   afterwards (second bootstrap 400). Backend coverage already exists in `test-api.sh`; this adds
   the UI pass.
2. Folder-level symlink validation: one card per show, Mark/Unmark without a partial badge, movies
   unchanged, and folder symlinks visible on disk under the output directory after Sync.

**Acceptance:** both are performed against the sandbox and recorded with concrete observations
(element/state, counts, links on disk). If the browser automation cannot run on this host, hand the
click-through to the operator and say so explicitly instead of claiming it passed.

## amd64 and doctor

- Cross-platform build: `docker buildx build --platform linux/amd64` for both API and Web from the
  repo root (no push), proving the images build for amd64 and not just aarch64. Note build time and
  any warnings.
- Doctor profile: `docker compose --profile doctor up --build -d` boots the doctor service and
  `docker compose -f $COMPOSE_FILE ps` runs inside it; tear the profile down afterwards.

**Acceptance:** both commands succeed and are recorded; images built for verification are not
promoted. If a build fails for an unrelated pre-existing reason, record the exact failure and stop
rather than patching unrelated build files.

## Stale item

`PENDING_TESTS.md` "Drift vs archived original" (compare `/codebase/Curatarr` with
`/codebase/archive/Curatarr`) refers to the pre-Docker layout and the old host path. It is stale:
the repository is published, `archive/` is legacy, and there is no second source tree. Do not
schedule it; if touched, mark it retired in `PENDING_TESTS.md` with a one-line reason.
