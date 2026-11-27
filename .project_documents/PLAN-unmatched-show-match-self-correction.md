# Fix unmatched show matching and scan self-correction

Status: draft — implementation plan.

## Context

Curatarr UI shows unmatched source show groups with episode labels such as `Latest S01E18`, but details are empty. Example error text: `No additional details available for this title.`

Investigation found:

- This is not a Peele's Kids TV Shows data defect.
- Peele's 10 show rows have valid `TmdbId`, poster, overview, and details. `/api/source-item-details` returns `available:true`.
- Selecting `Peele's Kids TV Shows` still shows all source groups, not only library items. The grid header showed `1073 total`.
- Unmatched means `TmdbId IS NULL OR TmdbId <= 0`; it is a grid view filter, not a library.
- Failing groups have episode numbers parsed from filenames, but no TMDB id.
- Details endpoint returns `available=false` when `TmdbId` is null.
- Current match search fails for exact stored titles with punctuation, regional suffixes, ampersands, or folder prefixes.
- `Refresh catalog` currently only refetches catalog/facets. It does not fetch metadata.

Relevant code:

- `Curatarr.Engine/MetadataProvider.cs` — `SearchTitlesAsync`, TMDB search.
- `Curatarr.Api/Program.cs` — `/api/source-item-details`, `/api/metadata/search`, `/api/metadata/match`, `/api/scan`, details backfill endpoint.
- `Curatarr.Engine/LibraryScanner.cs` — scan-time title parsing and TMDB search.
- `Curatarr.Web/src/components/PosterGrid.tsx` — Match UI, `normalizeTitleQuery`, `handleRefreshCard`.
- `Curatarr.Web/src/components/DetailModal.tsx` — no-details fallback.
- `Curatarr.Engine/LibraryGrid/ShowGrouping.cs` — show grouping and representative episode.
- `Curatarr.Engine/LibraryGrid/GridFilters.cs` — `IsUnmatched`.

## Task 1 — Improve match discovery

Investigate and implement a deterministic matching improvement that can find the titles found during manual investigation.

Successful manual investigation used shortened or normalized queries:

- `Hunted (US)` -> query `Hunted` -> TMDB TV `69828`. Episode title `The Internet Never Forgets` matched exactly.
- `Opal Hunters - Red Dirt Roadtrip` -> query `Opal Hunters` -> TMDB TV `207765`.
- `Pickle and Peanut` -> query `Pickle` -> TMDB TV `62853`.
- `⚠️ CANDIDATE FOR DELETION ⚠️ 'LOWDOWN' SERIES COPY` -> query `The Lowdown` -> TMDB TV `273247`.

Implement one or more of:

- normalized title search;
- punctuation stripping;
- `&` / `and` equivalence;
- colon and dash normalization;
- removal of regional suffixes such as `(US)`;
- warning-prefix and junk-prefix stripping;
- token-based fallback queries;
- episode-title validation where available.

Do not auto-apply broad low-confidence matches. Prefer candidate suggestions in Match UI. Auto-apply only when confidence is high and the match cannot reasonably target another show.

Keep manual matches protected. `ManuallyMatched = true` rows must not be overwritten by later scans or automatic matching.

Do not fabricate details when `TmdbId` is null. Keep `available=false`, but make it easier to reach Match from the details flow if appropriate.

## Task 2 — Confirm four safe matches in sandbox

Use the sandbox stack only. Do not mutate prod data during implementation or testing.

Follow `/home/michaelpeele/ai-projects/workflow.md`:

1. `docker compose build api web`
2. Recreate sandbox from new images.
3. Wait for `http://localhost:5001/api/bootstrapped`.
4. Run smoke checks.
5. Run `BASE=http://localhost:5001 WIZARD_ONLY=1 ./test-api.sh`.
6. Use full `./test-api.sh` in sandbox only if needed.

Seed sandbox from prod if needed to reproduce the unmatched groups.

For each safe title, test the Match flow with the corrected query and expected candidate:

| Folder/title | Rows | Expected TMDB TV id |
|---|---:|---:|
| `Hunted (US)` | 5 | `69828` |
| `Opal Hunters - Red Dirt Roadtrip` | 12 | `207765` |
| `Pickle and Peanut` | 80 | `62853` |
| `⚠️ CANDIDATE FOR DELETION ⚠️ 'LOWDOWN' SERIES COPY` | 8 | `273247` |

Exclude `Backrooms` from this TMDB partial-match test. Manual investigation found no safe TMDB TV match. The separate TVDB fallback backlog handles no-TMDB titles. Leave `Backrooms` unmatched, hidden, or deleted by user choice.

Acceptance checks:

- Match UI finds the expected candidate using the corrected query.
- Applying match reports the expected affected row count.
- Rows get positive `TmdbId`, poster, overview, and normalized title.
- `/api/source-item-details` returns `available:true` for a representative row.
- UI card shows poster and modal shows overview, creators/cast where TMDB supplies them.
- Unmatched filter no longer shows these four groups.
- Existing Peele's Kids TV Shows rows still show details.

## Task 3 — Make scans self-correcting

Investigate what actually runs on scan and catalog refresh.

Determine whether:

- `Refresh catalog` triggers only `/api/library-entries` and `/api/library-facets`;
- `/api/scan` upserts `SourceItems` only;
- `/api/scan` triggers `DetailsBackfill`;
- manual and automated scans use the same path;
- unmatched rows are reconsidered after matching logic changes.

Current observation: `PosterGrid.tsx` `handleRefreshCard` only refetches catalog/facets. It has a comment saying there is no per-show metadata endpoint.

Implement self-correction after fixes are deployed:

- after full scan and ad hoc scan, rerun the corrected matcher for unmatched rows;
- rerun `DetailsBackfill` for rows with TMDB id but missing rich detail fields;
- use batching and caching to avoid excessive TMDB calls;
- skip protected manual matches;
- record activity log entries for matches and backfills;
- make retries safe and idempotent.

Automated and ad hoc scans must both use the corrected logic.

## Tests

Add or update tests for:

- title normalization;
- `Hunted (US)` -> `Hunted`;
- `Opal Hunters - Red Dirt Roadtrip` -> `Opal Hunters`;
- `Pickle and Peanut` -> `Pickle`;
- LOWDOWN warning-prefix cleanup;
- low-confidence candidates are not auto-applied;
- manual matches are not overwritten;
- scan/ad hoc scan reruns matching and details backfill;
- details endpoint behavior for null and positive `TmdbId`.

Preserve existing uncommitted user work. Do not overwrite unrelated changes in `PosterGrid.tsx`, `client.ts`, `GridFilters.cs`, query files, or docs.

## Deliverables

- Root-cause confirmation in this plan.
- Chosen normalization/matching strategy.
- Code changes.
- Tests.
- Sandbox verification results.
- Promotion mode used.
- Manual verification notes in `.project_documents/PROGRESS.md`.
- Explicit statement that prod was not touched until sandbox passed.
