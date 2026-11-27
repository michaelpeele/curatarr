# Project Documentation — Curatarr

This folder is the canonical source of truth for **Curatarr** project state.
Every Curatarr session should start here before making changes.

The executable task queue is [`../plan.md`](../plan.md), written in looparr format: one short
checked item per single-shot task, linked to its context doc in this folder. Sprint context docs
are named `PLAN-looparr-<sprint>.md`.

## Index

| File | Purpose |
|------|---------|
| [`DESIGN.md`](./DESIGN.md) | High-level architecture, component design, decisions & rationale |
| [`TECHNICAL.md`](./TECHNICAL.md) | Implementation details — code layout, endpoints, data model, wiring |
| [`TESTING.md`](./TESTING.md) | How tests are run and updated — layers, exact commands, per-task rules, looparr validation |
| [`PROGRESS.md`](./PROGRESS.md) | What's done, what's in flight, what's blocked |
| [`PENDING_TESTS.md`](./PENDING_TESTS.md) | Tests needed/skipped/failing (inventory; run rules live in TESTING.md) |
| [`ROADMAP.md`](./ROADMAP.md) | Future goals, deferred ideas, known limitations |
| [`REMAINING-WORK-GROUPS.md`](./REMAINING-WORK-GROUPS.md) | Grouping and sequencing of remaining work |
| [`PLAN-deployment-operations-hardening.md`](./PLAN-deployment-operations-hardening.md) | Approved Group D sequence and implementation plan |
| [`BACKUP-RESTORE.md`](./BACKUP-RESTORE.md) | Operator runbook for SQLite backup, restore, and verification |
| [`TLS-REVERSE-PROXY.md`](./TLS-REVERSE-PROXY.md) | Supported HTTPS options: Tailscale, Caddy, nginx, and Traefik |
| [`CHECKPOINT.md`](./CHECKPOINT.md) | Latest session checkpoint (most recent work + next steps) |
| [`PLAN-looparr-baseline.md`](./PLAN-looparr-baseline.md) | Sprint context: restore the green xUnit baseline |
| [`PLAN-looparr-matching.md`](./PLAN-looparr-matching.md) | Sprint context: metadata providers, TVDB fallback, unmatched shows |
| [`PLAN-looparr-grid.md`](./PLAN-looparr-grid.md) | Sprint context: multiselect bulk bar, Rules Sync, bug report button |
| [`PLAN-looparr-tests.md`](./PLAN-looparr-tests.md) | Sprint context: engine unit tests, API/role coverage, browser validation |
| [`PLAN-looparr-packaging.md`](./PLAN-looparr-packaging.md) | Sprint context: single-container image (v1.1) |
| [`PLAN-looparr-scale.md`](./PLAN-looparr-scale.md) | Sprint context: multi-root scan, token auth, webhooks, watch state, PostgreSQL, Plex |
| [`PLAN-looparr-onboarding.md`](./PLAN-looparr-onboarding.md) | Sprint context: emails, library suggestions, Updates view, i18n |
| [`PLAN-looparr-refactor.md`](./PLAN-looparr-refactor.md) | Sprint context: Atomic Design frontend restructure |
| [`PROMOTION-folder-level-symlinks.md`](./PROMOTION-folder-level-symlinks.md) | ⏸ Pending promotion runbook: Step 0 backup/restore gate, deploy, verify, rollback |

## Template notice

Every project under `/codebase` should maintain a `.project_documents/` folder with
this same set of files (DESIGN, TECHNICAL, PROGRESS, PENDING_TESTS, ROADMAP, and a
CHECKPOINT updated at the end of each session).
