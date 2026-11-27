# Sprint refactor — Atomic Design frontend structure

Status: ready for looparr execution as a `(plan)` task. Sprint id `refactor`.

The `(plan)` task runs looparr's Plan questions + Plan write phases and replaces itself with the
generated checklist items; this file is the starting context.

## Goal

Migrate the flat `Curatarr.Web/src/components/` directory (16+ `.tsx` files) into an
atoms → molecules → organisms hierarchy with shared `theme/`, `hooks/`, `api/` directories, using
MetaDatarr's frontend as the pilot template (smallest surface): see
`/home/michaelpeele/ai-projects/MetaDatarr/code/frontend/.project_documents/MIGRATION_PLAN-atomic_design.md`.

## Current state (2026-11-26)

- `Curatarr.Web/src/` holds `App.tsx`, `main.tsx`, `api/client.ts`, `components/*` (PosterGrid,
  BottomBar, Sidebar, DetailModal, CalendarPage, RulesPage, UsersPage, ServerPage, PlexPage,
  ScheduleModal, FirstBootWizard, ActivityPage, LogsPage, SourcesPage, LibrariesPage,
  AcceptInvitePage, …), `lib/`, and `theme/tokens.css`.
- Large components (`PosterGrid.tsx` in particular) mix layout, data fetching, and dialog state;
  `App.tsx` owns view routing and data callbacks.
- No component tests, so a move must be verified by TypeScript, the Vite build, and a sandbox
  browser pass over every view.

## Requirements for the generated plan

1. **Behaviour-preserving.** No feature, style, or data-flow change; the served bundle must behave
   identically for every view (library, calendar, account, sources, libraries, rules, users,
   settings: path mappings, server, plex, activity, logs).
2. **Move in small committed steps.** One step per layer/batch (atoms first, then molecules, then
   organisms), each building green on its own, so a failure is easy to isolate and revert.
3. **Shared foundations before components.** Establish `theme/` (tokens + primitives), `hooks/`
   (e.g. `useViewport`, view/element hooks), and keep `api/client.ts` as the single API wrapper
   behind an `api/` boundary rather than inventing a second client.
4. **Extract the big ones deliberately.** `PosterGrid` should become a container plus presentation
   pieces (poster card, show card, toolbar, bulk bar, skeletons); keep the paging, debounce, pending
   sync, and Rolodex behaviour exactly as shipped — those are covered by Bug #7/#8/#9/#10 history in
   `PROGRESS.md`, so regressions are likely.
5. **No dependency churn.** Do not swap React/router/state libraries in this sprint.

## Verification

- `docker compose build web` (TypeScript + Vite) must pass after every step.
- Sandbox (`scripts/promote.sh --sandbox-only`) serves the new bundle; confirm the hash.
- Browser pass over each view with console error check; specifically re-check: search debounce
  timing, letter buckets, load-more paging, multiselect bulk bar position, pending add/hide frames,
  calendar month navigation, and the admin-only settings pages.
- Record the view-by-view result in `PROGRESS.md`; do not claim a view was checked if it was not.

## Out of scope

- No visual redesign, no new components or pages, no backend changes.
- No production deployment inside the task.
