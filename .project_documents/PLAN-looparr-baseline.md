# Sprint baseline — restore the green test baseline

Status: ready for looparr execution. Sprint id `baseline` (backend, tests only).
Looparr task: *Restore the green xUnit baseline*.

## Why this sprint exists

`Curatarr.Tests` is red on 2026-11-26 — 141 of 143 tests pass. Looparr runs `dotnet test` as the
validation round at the end of every sprint, so a red baseline makes every later sprint fail for a
reason unrelated to its work. Fix this first, then trust the gate.

Both failures are stale expectations left by the in-progress library-grid search/article work, not
new production bugs. Confirm that before changing either side.

## Restore the green xUnit baseline

Run:

```bash
docker run --rm -v "$PWD":/src -w /src mcr.microsoft.com/dotnet/sdk:10.0 \
  dotnet test Curatarr.Tests/Curatarr.Tests.csproj --nologo
```

### Failure 1 — `GridFilterTests.Sort_title_drops_leading_article_for_ordering`

`Curatarr.Tests/GridFilterTests.cs` expects:

```csharp
Assert.Equal("Cat in the hat", GridFilters.SortTitle("The cat in the hat"));
```

`Curatarr.Engine/LibraryGrid/GridFilters.cs` `SortTitle` strips the leading `The`/`A`/`An` and
returns the remainder unchanged, so it returns `cat in the hat`.

Decide the contract before editing:

- The sort key is only used for ordering. Check how `LibraryEntriesQuery` compares it — if the
  comparison is ordinal-ignore-case, capitalization has no effect on results and the test's
  expectation is cosmetic.
- If the intended contract is a capitalized sort key (matching `DisplayTitle`'s style), fix
  `SortTitle` and keep the test.
- If the intended contract is case-preserving, update the test to the real value and say so in
  `PROGRESS.md`.

Do not change `DisplayTitle`/`FirstLetter` bucketing behaviour in this task — they are covered by
adjacent passing tests (`FirstLetter_uses_display_title_for_article_titles`,
`Normalized_article_haystack_still_matches_substring_tokens`).

### Failure 2 — `LibraryRuleTests.Migration_applies_cleanly_to_throwaway_sqlite`

`Curatarr.Tests/LibraryRuleTests.cs` ends with:

```csharp
Assert.Contains("AddActivityEvents", db.Database.GetAppliedMigrations().Last());
```

The newest migration is now `20261118130000_AddCalendarDates`, so the assertion is
name-and-order brittle. Replace it with contract assertions that stay true as migrations are added:

- every migration in `CuratarrDbContext` is applied (`GetAppliedMigrations()` count equals the
  migrations assembly's migration list), and
- `AddActivityEvents` is still among the applied migrations (keep the original guarantee), and
- the table/column checks already above it still run (`LibraryRules`, `LibraryRuleRuns`,
  `SetByRule` on approvals and hides, `UnhideRequestedAt`).

## Acceptance criteria

- `dotnet test Curatarr.Tests/Curatarr.Tests.csproj` exits 0 with 143/143 passing.
- No test is deleted and no assertion is weakened: coverage for sort-key article handling and for
  the rules/activity migration set still exists.
- If `SortTitle` itself changed, the change is minimal and `LibraryEntriesQuery` ordering plus the
  letter buckets are re-checked by the existing tests.
- `git diff` touches only `Curatarr.Tests/*` and, at most, `SortTitle` in
  `Curatarr.Engine/LibraryGrid/GridFilters.cs`.

## Tests and verification

- The SDK-container `dotnet test` run above (paste the summary line and exit code).
- `git diff --check`.
- No sandbox or prod step is required for a test-only change; if production code changed, follow
  `../workflow.md` and note the result in `PROGRESS.md`.

## Out of scope

- No new test coverage for the scanner, symlink engine, or metadata provider (that is the
  `sprint:tests` work in `PLAN-looparr-tests.md`).
- No behaviour changes to search, sort display, or letter bucketing beyond the decision above.
