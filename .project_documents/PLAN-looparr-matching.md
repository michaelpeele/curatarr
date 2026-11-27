# Sprint matching — metadata providers and unmatched shows

Status: ready for looparr execution. Sprint id `matching` (backend).

Three plans already exist; this doc is the shared context and sequencing for that sprint. Read the
linked plan for the task you are running, then this file for the cross-task rules.

| Order | Task | Context doc |
|---|---|---|
| 1 | Add provider registry and priority settings | [`PLAN-metadata-provider-priority-settings.md`](./PLAN-metadata-provider-priority-settings.md) |
| 2 | Add TVDB as a fallback metadata matcher | [`PLAN-tvdb-fallback-matcher.md`](./PLAN-tvdb-fallback-matcher.md) |
| 3 | Fix unmatched-show matching and scan self-correction | [`PLAN-unmatched-show-match-self-correction.md`](./PLAN-unmatched-show-match-self-correction.md) |

Each task is one looparr run and ends with the sprint validation round.

## Shared current state (2026-11-26)

- Metadata lookup is TMDB-only. `Curatarr.Engine/MetadataProvider.cs` defines `IMetadataProvider`
  with TMDB numeric IDs, `TmdbMetadataProvider`, and a `FakeMetadataProvider` used when no API key
  is configured.
- `SearchTitlesAsync`, `/api/metadata/search`, `/api/metadata/match`, `SourceItem.ManuallyMatched`,
  and the admin Unmatched view / Match modal already exist (Sprint 5 #5).
- Settings navigation: `Curatarr.Web/src/components/Sidebar.tsx` (`ViewKey`, `SETTINGS_CHILDREN`)
  and the view switch in `Curatarr.Web/src/App.tsx`. There is no metadata-provider page yet.
- `ROADMAP.md` queues MetaDatarr as a future local cache; this sprint must not depend on it.

## Shared rules

1. **Order is the foundation.** Task 1 introduces the provider-neutral contract, the registry, and
   the saved priority order. Tasks 2 and 3 must consume that instead of re-adding their own list.
2. **Do not break existing matches.** `SourceItem.TmdbId` and every existing API field stay valid.
   New provider/provider-id fields are additive, and rows matched by TVDB still expose a positive
   ID in the provider-specific column with `TmdbId` null.
3. **Manual matches win.** `ManuallyMatched = true` rows are never overwritten by fallback matching
   or re-scans.
4. **TMDB-only detail columns stay honest.** When a match has no TMDB id, TMDB-sourced detail
   columns (`GenreIds`, `Rating`, `ProductionCompanies`, `Networks`, `Director`, `Creators`,
   `Cast`, poster from TMDB) stay null/empty. Do not fabricate details.
5. **Sandbox has no TMDB key — and no TVDB key until an admin adds one.** Verify the
   `available:false` / "needs credentials" paths explicitly; use `FakeMetadataProvider` for unit
   coverage instead of network calls.
6. **Migrations are additive.** One EF migration per task that needs schema, with a descriptive
   name; the migration test from `PLAN-looparr-baseline.md` must stay green.
7. **Log without secrets.** Fallback attempts, provider errors, and rate limits are logged and may
   appear in Activity/Logs; API keys and tokens never do.

## Tests for the sprint

Unit coverage (in `Curatarr.Tests`) for provider order resolution, TMDB-empty and TMDB-error
fallback, both-providers-fail, unconfigured TVDB, order validation (duplicates, unknown ids, empty
ids), and title-normalisation cases listed in task 3's plan.

Sandbox checks per task: `GET /api/metadata/search` and `POST /api/metadata/match` behaviour, the
new Settings page (admin-only), and persistence across reload. Record results in `PROGRESS.md` and
run the sprint validation command from `TESTING.md`.

## Out of scope

- No automatic low-confidence auto-matching that could target the wrong show.
- No production changes before sandbox verification; promotion stays an operator step.
- No MetaDatarr work.
