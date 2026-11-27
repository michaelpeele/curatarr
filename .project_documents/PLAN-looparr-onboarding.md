# Sprint onboarding and reach — emails, suggestions, Updates, i18n

Status: ready for looparr execution. Sprint id `onboarding`.

## Email templates

**Current:** `Curatarr.Api/EmailSender.cs` sends plain links — `SmtpEmailSender` when `Smtp__*` is
configured, `ConsoleEmailSender` otherwise (links appear in `docker logs`; used by `test-api.sh` and
the invite flow).

**Scope:**

- Branded HTML plus a plain-text fallback for: invite, password reset, email-change confirmation.
- Keep the same links, tokens, and expiry behaviour; the console sender keeps printing the same
  usable link so `test-api.sh`/`INVITE_E2E=1` continue to pass.
- Drive the app name/URL from configuration (`Frontend__BaseUrl`) — no hardcoded host.
- Escape all interpolated values (display name, library name) and never include passwords.

**Tests:** xUnit for template rendering (subject, link present, HTML-escaped inputs, plain-text
alternative); sandbox invite that produces a working link plus the console fallback path.

## Library suggestions

**Current:** `ROADMAP.md` "Library suggestions — add to library suggestions from unwatched
metadata". No model or UI exists.

**Scope:**

- Derive suggestions from catalog metadata the app already stores (genres, ratings, studios/networks,
  people, year) and unwatched state once available; keep it deterministic and explainable ("Because
  it matches Animation + G in this library").
- Suggestions are advisory: never auto-approve. One click marks an item for the library through the
  existing approve API, with the usual Sync note.
- Admin/member scoping follows the library membership rules already enforced for approve.
- Ship behind a review surface (a Suggestions section on the library page or a dedicated view);
  choose the smallest surface that fits the current navigation.

**Tests:** xUnit for scoring/filtering and for exclusion of already-approved/hidden items;
`test-api.sh` for the read endpoint's auth; sandbox UI check for the suggestion cards and one-click
mark.

## Updates page

**Current:** no Updates view. `ROADMAP.md` asks to review Splitarr's Phase 2 Updates mockup and
consider its compact layout.

**Scope:**

- First read the Splitarr reference (sibling project `../splitarr`) and record the adopted/adapted
  layout in this doc or a short research note.
- A compact Updates view listing recent Activity entries (scan, reconcile, matches, rule applies,
  Plex refreshes) with day grouping and a filter by category — reusing the existing Activity API and
  SignalR stream rather than a new data model.
- If the review concludes the Activity page already covers it, say so and close the item instead of
  duplicating a page.

**Tests:** `test-api.sh` stays green (no new endpoint if Activity is reused); sandbox browser check
of grouping/filtering and live updates; record the decision in `PROGRESS.md`.

## i18n

Run as a `(plan)` task; it needs its own generated plan.

- Decide the extraction approach (react-i18next or a minimal dictionary), the default locale
  (`en`), and persistence (user preference vs browser).
- Extract user-facing strings from the components and keep server-side messages (validation,
  Activity details) translatable or documented as English-only for v1.
- Language switch in Settings/Account, `<html lang>` updated, `Intl` date/number formatting with the
  selected locale, and the Calendar month names localized.
- Guard against layout breakage: verify the longest translated strings on mobile and tablet.

**Tests:** xUnit for any server-side message catalog; a frontend check that the switch changes
visible copy and persists; no missing-key placeholders in the default locale.

## Out of scope

- No re-theming, no routing rewrite, no new navigation model.
