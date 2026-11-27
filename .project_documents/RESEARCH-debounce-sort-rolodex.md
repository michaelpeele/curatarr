# Research — debounce 1250 ms, article-aware sort/display, rolodex jump

Status: analyzed 2026-11-20. No code changes or deployment in this analysis pass.

## User direction

Verbatim direction:

> 1). Reduce to 1250ms. 1500ms slightly too long.
> 2) ordering in poster list should be on word after “The” they are still appearing in “T” section. Capitalize so it reads “The” in the card.
> 3) Rolodex sidebar should not filter only move to that letter

Follow-up direction:

> Analyze if you can reproduce and sandbox, proceed to prod. Ask me to flip
> Document first
> After analysis and documentation then provide me a prompt to do next steps with implement sandbox promote and flip

This document is the documentation artifact. Code changes, sandbox promotion, prod deployment, standby deployment and flip are deferred to the handoff prompt.

## Reproduction

Reproduced in the sandbox UI at `http://localhost:5174/?cb=consolecheck20261120` with bundle `http://localhost:5174/assets/index-OR4UnJgd.js`, logged in as `michael.peele@gmail.com`.

Steps and observed DOM:

1. Search input: `input[type="search"][aria-label="Search titles, cast, crew"]`.
2. Typed `cat in the hat`, waited 1800 ms.
3. Headings mounted: `letter-C`, `letter-E`, `letter-F`, `letter-T`.
4. Scrolled `main` to the bottom so lazy-mounted cards rendered.
5. DOM showed:
   - `Cat in the Hat, the (1971) — 1080p`
   - `Cat in the Hat, the (2003) — 1080p`
   - Both strings appeared in `img[alt]` and card text.
6. Result: `hasOldDisplay=true`, `hasDesiredDisplay=false`, `bodyHasLoading=false`.

Conclusions:

- The leading article is currently moved to the end in displayed card text. Reproduced.
- `The Cat in the Hat` still appears under `T`. Preserve that bucket behavior.
- The current 1500 ms debounce was already verified in the prior Bugs #7/#8 UAT. Reducing it to 1250 ms is a direct constant change with a new verification pass.

## Current code findings

### Debounce

`Curatarr.Web/src/components/PosterGrid.tsx:571`:

```ts
const SEARCH_DEBOUNCE_MS = 1500;
```

Change to `1250`.

### Article handling

`PosterGrid.tsx:865-883` currently has:

- `labelFor(item)`: original movie/show title.
- `normalizeLeadingArticle(title)`: transforms `The Cat in the Hat` into `Cat in the Hat, the`.
- `letterFor(label)`: first `A-Z` character or `#`.
- `titleForEntry(entry)`: original title/group title.

`normalizeLeadingArticle` is used in two places:

- Display text in `PosterCard` around `PosterGrid.tsx:2861-2870` and `ShowCard` around `PosterGrid.tsx:3013-3018`. This is the reproduced display bug.
- Non-paged search haystacks around `PosterGrid.tsx:1770-1771`. Keep search normalization so word-anywhere search remains supported.

`PosterGrid.tsx:2051`:

```ts
const sorted = [...entries].sort((a, b) => titleForEntry(a).localeCompare(titleForEntry(b)));
```

Sorting currently uses original title. `The Cat in the Hat` therefore sorts under `T`.

`PosterGrid.tsx:2052-2057` groups by `letterFor(titleForEntry(entry))`. Keep this so titles stay in the `T` section.

### Server search/sort

`Curatarr.Engine/LibraryGrid/GridFilters.cs:90-99` keeps `MatchesTokens` as substring token-AND. No begins-with code exists. Keep this behavior.

`GridFilters.cs:101-107` `FirstLetter(label)` uses the raw label first `A-Z` character. Keep it for letter bucketing/filtering.

`Curatarr.Engine/LibraryGrid/LibraryEntriesQuery.cs:75` and `:111` append `GridFilters.NormalizeLeadingArticle(...)` to the haystack. Keep this for word-anywhere search.

`LibraryEntriesQuery.cs:116-119` filters with `MatchesTokens` and raw-title `FirstLetter`. Keep raw title for letter filtering.

`LibraryEntriesQuery.cs:151-155` sorts with raw title:

```csharp
var byTitle = string.Compare(a.Title, b.Title, StringComparison.OrdinalIgnoreCase);
```

Change sort key only to the title with leading article stripped. Keep `Candidate.Title` original.

`Curatarr.Engine/LibraryGrid/LibraryGridDtos.cs:70-78` defines `LibraryEntriesPageDto` with `Total`, `Offset`, `Limit`, `HasMore`, `MediaType`, `Entries`. No letter offset metadata exists.

`LibraryEntriesQuery.cs:159-167` constructs the page DTO after sorting and paging.

`Curatarr.Web/src/api/client.ts:51-58` defines `LibraryEntriesPage`; add any new metadata here when the DTO changes.

`Curatarr.Tests/LibraryEntriesQueryTests.cs:23-27` has a local `Build(...)` helper. Add focused tests there for sort/offset behavior.

### Rolodex

`PosterGrid.tsx:2059-2067` `jumpTo(letter)` currently toggles `letterFilter` in the paged path:

```ts
if (PAGING_ENABLED) {
  setLetterFilter((current) => (current === letter ? null : letter));
  return;
}
```

`PosterGrid.tsx:2755-2787` renders the Rolodex sidebar. Buttons call `jumpTo(letter)`. Active styling currently uses `displayGroups.has(letter) || letterFilter === letter`.

`PosterGrid.tsx:2619-2620` group headings use `id={`letter-${letter}`}`.

`PosterGrid.tsx:2473-2475` shows a paged `Letter: X ✕` chip. If rolodex stops setting `letterFilter`, remove or rework this chip.

## Proposed fix

### 1. Debounce

Change `SEARCH_DEBOUNCE_MS` from `1500` to `1250`. Debounced paths and request cancellation remain unchanged.

### 2. Article display and sort

Use three separate title concepts:

1. Search haystack title: current `normalizeLeadingArticle` output (`Cat in the Hat, the`). Keep for haystacks only.
2. Sort title: title with leading `The|A|An` removed (`Cat in the Hat`). Use for ordering only.
3. Display title: original title with the first non-space character capitalized (`The Cat in the Hat`). Use in `PosterCard` text/alt and `ShowCard` text/alt.

Frontend:

- Add `sortTitle(title: string): string` stripping leading `The|A|An` and trimming whitespace.
- Add `displayTitle(title: string): string` capitalizing the first non-space character while preserving the leading article.
- Keep `normalizeLeadingArticle` only for non-paged search haystacks.
- Change `sorted` comparator to compare `sortTitle(titleForEntry(...))`, with original title as tie-breaker if needed.
- Keep `letterFor(titleForEntry(entry))` so `The Cat in the Hat` remains in `T`.

Server:

- Add `GridFilters.SortTitle(string? title)` stripping leading `The|A|An`.
- Use `SortTitle` in `LibraryEntriesQuery.cs` sorting only.
- Keep `NormalizeLeadingArticle` in haystacks.
- Keep `FirstLetter(c.Title)` for letter filter.
- Keep `Candidate.Title` original.

Tests:

- `GridFilterTests`: sort stripping for `The`/`A`/`An`, no-article unchanged, null/whitespace safe.
- `LibraryEntriesQueryTests`: ordering ignores leading article while bucket/filter still uses original title.

### 3. Rolodex jump-only

Goal: sidebar click moves/scrolls to the target letter. It must not set `letter=` on `/api/library-entries` and must not apply a letter filter.

Preferred design:

- Extend `LibraryEntriesPageDto` with `letterOffsets`, a stable map from `A`..`Z`/`#` to the first index in the full visible sorted list.
- Compute offsets after all filters/search/view processing and sorting, before paging.
- Expose `letterOffsets` in `client.ts` `LibraryEntriesPage`.
- In paged `jumpTo(letter)`:
  - If `letter-${letter}` exists in DOM, scroll it into view.
  - Otherwise fetch the page window containing `letterOffsets[letter]` with `letter: null`, using replace semantics, then scroll to the rendered anchor.
  - Track a pending jump target so the scroll happens after the new page renders.
- In non-paged mode keep current direct scroll behavior.
- Remove paged use of `letterFilter` for rolodex navigation and remove the `Letter: X ✕` chip if no longer set.
- Update sidebar active styling to use a jump-target/visible anchor state instead of `letterFilter`.

Compatibility:

- Keep `letter` in `LibraryEntriesParams` and server filtering support, but do not set it from the Rolodex.

Tests:

- Unit test `letterOffsets` from `LibraryEntriesQueryTests`.
- Playwright: clicking `T` does not create an `/api/library-entries?...letter=T` request and scrolls to `letter-T`.

## Verification plan

Code changes are not included in this analysis pass. Later implementation pass must follow sandbox-first workflow:

1. Preserve all dirty work. Do not touch:
   - `Curatarr.Web/nginx.conf`
   - `configs/Caddyfile.template`
   - `.project_documents/RESEARCH-bug-9.md`
   - `.project_documents/RESEARCH-bug-10.md`
2. `git diff --check`.
3. `./scripts/promote.sh --sandbox-only`; confirm API/web build, TypeScript and Vite pass.
4. New web bundle hash must differ from current `index-OR4UnJgd.js`.
5. Sandbox smoke and `BASE=http://localhost:5001 WIZARD_ONLY=1 ./test-api.sh` must pass.
6. Cache-bust `http://localhost:5174/?cb=...`; confirm served bundle is new.
7. Playwright DOM/computed-style checks, not screenshots:
   - Type one character at a time with controlled timing: exactly one `/api/library-entries` request for the final query after 1250 ms; no `Loading library…` flash.
   - Search `cat in the hat`; assert target found and card text/alt read `The Cat in the Hat` with capital `The`.
   - Assert title ordering ignores leading article while `The Cat in the Hat` stays in `letter-T`.
   - Click Rolodex `T`; assert no `letter=` request, no active letter filter chip, and viewport/anchor moves to `letter-T`.
   - Regression-check add/pending/hide/cancel, load-more offsets, 2500 ms delayed `/api/library-entries`, no stuck loading, console errors.
8. Stop before prod on any failure.
9. Update docs only after green sandbox: append checked UAT entry to `.project_documents/PROGRESS.md`; update `ROADMAP.md` only for these follow-ups.

## Deployment/flip plan

After green sandbox and docs:

1. `./scripts/promote.sh --prod-only`; confirm prod smoke and legacy `:5173` serves the new bundle. No Funnel source/config edits.
2. Tag verified images locally as `1.1.5` (confirm tag during implementation) with no registry push:
   - `ghcr.io/michaelpeele/curatarr-api:<tag>`
   - `ghcr.io/michaelpeele/curatarr-web:<tag>`
3. Current active slot is blue `1.1.4` rw; green standby is `1.1.3` ro. Next standby deploy targets green.
4. Use absolute env override paths for `BLUE_ENV_FILE`, `GREEN_ENV_FILE`, `EDGE_ENV_FILE`; change only the standby env release tag.
5. Deploy standby with `./scripts/promote.sh --deploy-standby`, then smoke with `--smoke-standby`. Smoke standby web/API and public routes `:15173`/`:5181` as applicable.
6. Do not flip without explicit approval. When approved, use:
   - `./scripts/promote.sh --flip --confirm-cutover`
   - Never `d4-cutover.sh flip`.
   - Do not run `d4-cutover.sh prepare` or status after writing release env values.
   - Use absolute backup paths:
     - `BACKUP_DB=/home/michaelpeele/ai-projects/Curatarr/state/cutover/curatarr.db`
     - `BACKUP_KEYS_DIR=/home/michaelpeele/ai-projects/Curatarr/state/cutover/data-protection-keys`
7. Ask exact flip question once deployment/smoke is green: `Approve flip from blue to green?` Wait for explicit approval.

## Constraints

- Work only in `/home/michaelpeele/ai-projects/Curatarr`.
- Preserve all existing dirty work.
- No git commit, git tag, or git push.
- No registry push.
- No Tailscale/Funnel/Caddy source config edits.
- Do not revisit unrelated prior fixes except regression checks.
- Use DOM/computed-style browser checks, not screenshots.
