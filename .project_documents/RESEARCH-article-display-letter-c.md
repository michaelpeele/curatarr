# Research — article-normalized card display and letter-C bucket

Status: analyzed 2026-11-20. No code changes or deployment in this analysis pass.

## User direction

Verbatim direction:

> Search is fixed. However you reverted the. I want this behavior.
> “The Cat in the hat” is the title
> It should show as
> “Cat in the hat, The” in the poster card
> It should appear under Rolodex item C, leading “The” ignored in sort order as behavior. Analyze update into markdown, then provide prompt to take to new chat

Interpretation:

- Stored/source title remains `The Cat in the hat`.
- Poster-card text and `img[alt]` must read `Cat in the hat, The` with a capital `The`.
- The title must appear in Rolodex bucket `C`, not `T`.
- Ordering must continue to ignore the leading article: sort key is `cat in the hat`.
- The 1250 ms debounce, normalized search haystacks, scroll-only Rolodex, and `letterOffsets` stay as implemented.

This document supersedes only the display and bucket choices in `RESEARCH-debounce-sort-rolodex.md`, which had proposed original-title display and raw-title buckets.

## Current behavior after 1.1.5

Verified in the shipped 1.1.5 bundle `index-k4onW4qp.js`:

- Search finds `The Cat in the Hat`.
- Poster cards display `The Cat in the Hat (1971)` / `The Cat in the Hat (2003)`.
- The title is grouped under `letter-T`.
- Sorting ignores the leading article (`SortTitle` / `sortTitle`).
- Rolodex clicks scroll; they do not set `letter=`.
- Paged responses include `letterOffsets`, currently computed from the raw title.

Current helper state in `Curatarr.Web/src/components/PosterGrid.tsx`:

- `869-874`: `normalizeLeadingArticle()` returns `Cat in the Hat, the` — trailing article is lowercase.
- `876-884`: `sortTitle()` strips leading `The|A|An` and trims.
- `886-890`: `displayTitleFor()` only capitalizes the first non-space character; it preserves the leading article.
- `892-895`: `letterFor()` returns the first `A-Z` character or `#`.
- `1802-1803`: search haystacks use `normalizeLeadingArticle()`.
- `2084`: sorting uses `sortTitle(titleForEntry(a)).localeCompare(sortTitle(titleForEntry(b)))`.
- `2088`: groups use `letterFor(titleForEntry(entry))` — raw title, so `The ...` lands under `T`.
- `2895-2896` and `3050`: card text/alt use `displayTitleFor()` — original title with capital first letter.

Server state:

- `GridFilters.cs:29-42`: `NormalizeLeadingArticle()` moves the article to the end with lowercase article.
- `GridFilters.cs:45-58`: `SortTitle()` strips leading `The|A|An`.
- `GridFilters.cs:118`: `FirstLetter()` reads the first `A-Z` character.
- `LibraryEntriesQuery.cs:75` and `:111`: haystacks append `NormalizeLeadingArticle()`.
- `LibraryEntriesQuery.cs:118`: optional letter filter uses `FirstLetter(c.Title)` on the raw title.
- `LibraryEntriesQuery.cs:151-156`: sort uses `GridFilters.SortTitle(a.Title)` / `SortTitle(b.Title)`; tie-break uses `SortKey`.
- `LibraryEntriesQuery.cs:158-163`: `letterOffsets` uses `FirstLetter(visible[index].Title)` on the raw title.
- `LibraryGridDtos.cs:78` and `client.ts` already carry `letterOffsets`; no DTO/type change is needed.

## Desired title concepts

Use three distinct title concepts. Do not collapse them.

| Concept | Example output | Used for |
| --- | --- | --- |
| Search haystack | `Cat in the Hat, the` | Word-anywhere matching, client and server |
| Sort key | `Cat in the Hat` | Ordering only, client and server |
| Display/bucket title | `Cat in the Hat, The` | Card text, `img[alt]`, Rolodex bucket, `letterOffsets`, optional letter filter |

The display/bucket title must preserve the rest of the title casing. Only the moved article is capitalized: `The` / `A` / `An`.

## Proposed frontend changes

File: `Curatarr.Web/src/components/PosterGrid.tsx`

1. Keep `SEARCH_DEBOUNCE_MS = 1250` unchanged.
2. Keep `normalizeLeadingArticle()` unchanged for haystacks at `1802-1803`.
3. Keep `sortTitle()` unchanged. Sorting already ignores the leading article.
4. Replace `displayTitleFor()` at `886-890` with article-moving display logic:

```ts
function displayTitleFor(title: string): string {
  const value = title.trim();
  const match = /^(the|a|an)\s+(.+)$/i.exec(value);
  if (!match) {
    const first = value.search(/\S/);
    return first < 0 ? value : value.slice(0, first) + value.charAt(first).toUpperCase() + value.slice(first + 1);
  }
  const [, article, restValue] = match;
  const rest = restValue.trim();
  if (!rest) return value;
  const articleDisplay = article.charAt(0).toUpperCase() + article.slice(1).toLowerCase();
  return rest.charAt(0).toUpperCase() + rest.slice(1) + ", " + articleDisplay;
}
```

5. Change the grouping line at `2088` so buckets use the display title:

```ts
const letter = letterFor(displayTitleFor(titleForEntry(entry)));
```

   Keep `letterFor()` itself as a simple first-letter helper. Only one call site exists.

6. Leave `PosterCard` and `ShowCard` calls at `2895-2896` and `3050` as `displayTitleFor(...)`; the helper change is enough.
7. Leave `jumpTo()` scroll-only behavior unchanged. Anchors will now be `letter-C` for `The Cat in the Hat`.
8. Leave paged `letterOffsets` state, pending-jump ref, and fetch-window logic unchanged.

## Proposed server changes

File: `Curatarr.Engine/LibraryGrid/GridFilters.cs`

1. Keep `NormalizeLeadingArticle()` and `SortTitle()` unchanged.
2. Add `DisplayTitle(string? title)` that applies the same three prefixes and returns the rest with a capitalized trailing article:

```csharp
/// <summary>Display/bucket title: "The Cat" -> "Cat, The".</summary>
public static string? DisplayTitle(string? title)
{
    if (string.IsNullOrWhiteSpace(title)) return title;
    var value = title.Trim();
    var prefix = value.StartsWith("the ", StringComparison.OrdinalIgnoreCase) ? "the "
        : value.StartsWith("a ", StringComparison.OrdinalIgnoreCase) ? "a "
        : value.StartsWith("an ", StringComparison.OrdinalIgnoreCase) ? "an "
        : null;
    if (prefix is null) return value;
    var article = prefix.TrimEnd();
    var rest = value[prefix.Length..].Trim();
    if (rest.Length == 0) return title;
    var articleDisplay = char.ToUpperInvariant(article[0]) + article[1..].ToLowerInvariant();
    return char.ToUpperInvariant(rest[0]) + rest[1..] + ", " + articleDisplay;
}
```

3. Do not change `FirstLetter()`.

File: `Curatarr.Engine/LibraryGrid/LibraryEntriesQuery.cs`

1. Keep haystacks and sort unchanged.
2. Change line `118` so optional letter filtering uses the display title:

```csharp
.Where(c => letter is null || GridFilters.FirstLetter(GridFilters.DisplayTitle(c.Title)) == letter)
```

3. Change line `161` so `letterOffsets` uses the display title:

```csharp
var bucket = GridFilters.FirstLetter(GridFilters.DisplayTitle(visible[index].Title));
```

4. Keep `Candidate.Title` raw and `LibraryEntryDto.Title` raw. Frontend rendering owns display text.

No changes needed in `LibraryGridDtos.cs` or `Curatarr.Web/src/api/client.ts`.

## Focused tests

`Curatarr.Tests/GridFilterTests.cs`

- Add `Display_title_moves_article_with_capital_article`:
  - `The cat in the hat` -> `Cat in the hat, The`
  - `A Title` -> `Title, A`
  - `An Example` -> `Example, An`
  - `Cinderella` -> `Cinderella`
  - null and whitespace inputs preserved.
- Add `FirstLetter_uses_display_title_for_article_titles`:
  - `FirstLetter(DisplayTitle("The Cat in the hat")) == "C"`
  - `FirstLetter(DisplayTitle("Cinderella")) == "C"`
- Keep existing `NormalizeLeadingArticle` haystack tests unchanged.

`Curatarr.Tests/LibraryEntriesQueryTests.cs`

- Update the existing sort/offset test renamed to `Sort_ignores_leading_article_but_letter_offsets_use_display_title`.
- Use rows such as `Zebra`, `The Apple`, `Banana`, and `The Cat in the Hat`.
- Expected entry order from `SortTitle`: `The Apple`, `Banana`, `The Cat in the Hat`, `Zebra`.
- Expected offsets: `A=0`, `B=1`, `C=2`, `Z=3`.
- Assert no `T` offset for `The Cat in the Hat`.

## Sandbox verification plan

Code changes are not included in this analysis pass. A later implementation pass must follow the sandbox-first workflow.

1. Preserve all dirty work. Do not touch:
   - `Curatarr.Web/nginx.conf`
   - `configs/Caddyfile.template`
   - `.project_documents/RESEARCH-bug-9.md`
   - `.project_documents/RESEARCH-bug-10.md`
2. `git diff --check`.
3. `./scripts/promote.sh --sandbox-only`; build API and web, confirm TypeScript and Vite pass, sandbox smoke passes, and `BASE=http://localhost:5001 WIZARD_ONLY=1 ./test-api.sh` passes.
4. New web bundle must differ from the currently served `index-k4onW4qp.js`.
5. Cache-bust `http://localhost:5174/?cb=...`; confirm the served bundle hash matches the new build.
6. Playwright DOM/computed-style checks only, no screenshots:
   - Controlled per-character typing: exactly one `/api/library-entries` request after 1250 ms; zero during typing; no `Loading library…` flash.
   - Search `cat in the hat`; assert cards exist and text/alt read `Cat in the hat, The` with capital `The`; assert no raw `The Cat in the Hat` display and no lowercase `, the` suffix.
   - Assert `The Cat in the Hat` appears in `letter-C`, not `letter-T`; group titles remain ordered by the article-stripped sort key.
   - Click Rolodex `C`; assert no `letter=C` request, no `Letter:` chip, and viewport scrolls to `letter-C`.
   - Regression-check add/pending/hide/cancel, load-more offsets, 2500 ms delayed `/api/library-entries`, no stuck loading, and console/page errors. Ignore only the known probe-tool `dialog.dismiss` message.
7. Stop before prod on any failure.
8. After green sandbox, append a checked UAT entry to `.project_documents/PROGRESS.md` and update only the relevant `ROADMAP.md` follow-up rows.

## Deployment note

Current live state at analysis time: active green `1.1.5` rw, standby blue `1.1.4` ro; public `:5180` serves `index-k4onW4qp.js`. Do not promote, tag, deploy standby, or flip in this analysis pass. Any later deployment must follow `workflow.md`, use absolute env override paths, and ask `Approve flip from blue to green?` or the slot-appropriate equivalent before any flip. No registry push and no git commit/tag/push.

## Constraints

- Work only in `/home/michaelpeele/ai-projects/Curatarr`.
- Preserve all existing dirty work.
- No git commit, git tag, or git push.
- No registry push.
- No Tailscale/Funnel/Caddy source config edits.
- Do not run `promote.sh --status`, `d4-cutover.sh`, or any flip/rollback command in this analysis pass.
- Use DOM/computed-style browser checks, not screenshots.
