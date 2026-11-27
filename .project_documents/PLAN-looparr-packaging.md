# Sprint packaging — single container image (v1.1)

Status: ready for looparr execution as a `(plan)` task. Sprint id `packaging`.

The `(plan)` task runs looparr's Plan questions + Plan write phases, then replaces itself with the
generated checklist items. Use this file as the starting context; the generated
`.project_documents/PLAN-<slug>.md` becomes the per-task detail.

## Goal

Ship a single image/container that serves the ASP.NET Core API and the built React SPA, as a
simpler alternative to today's `curatarr-api` + `curatarr-web` (nginx) pair — without breaking the
existing split deployment.

## Current state (2026-11-26)

- Two images, two containers: `curatarr-api` (Kestrel, `/api` + `/hubs`) and `curatarr-web` (nginx
  serving `dist/` and proxying `/api` and `/hubs`). Release install uses
  `docker-compose.release.yml` with published GHCR images tagged `1.0.0`/`1.0`/`latest`.
- Production runs D4 blue/green slots (`configs/slot-*.env`, edge proxy on `:5180`, Tailscale
  Funnel → edge). Slots run separate api/web containers with distinct ports and `COOKIE_NAME`.
- `.github/workflows/publish-images.yml` publishes multi-arch images on `v*` tags; manual dispatch
  publishes the SHA tag only.
- The web app uses relative `/api/*` paths, so a same-origin single container needs no CORS change.

## Requirements to carry into the generated plan

1. Serve the built SPA from the API (`UseStaticFiles` from `wwwroot`, `index.html` fallback for
   client routes), remove the nginx hop, and keep SignalR negotiation plus WebSocket upgrade working
   without a proxy.
2. Reconcile routing/networking: `/api/*`, `/hubs/*`, auth cookie name/domain, Tailscale/edge/Caddy
   topology, and the current split-compose service names as they appear in docs and scripts.
   Document current vs target explicitly.
3. Build: multi-stage Dockerfile (Node build → copy `dist` into the .NET publish output), explicit
   tag `curatarr:${CURATARR_VERSION:-latest}`.
4. Config/env parity: ports, `Frontend__BaseUrl`, `COOKIE_NAME`, `/output` and `/app/data` volumes,
   plus sandbox and release compose variants.
5. Operational impact: D4 blue/green slots run api/web today and the edge routes to their upstreams
   — the single container needs its own slot topology and rollback story. Healthcheck, logging
   (Serilog file sink paths), and startup migration must keep working in one process.
6. Migration/rollback for existing deployments: the split image pair stays supported; document how
   to switch, and how to fall back.

## Suggested phases

- **A — map and prove:** architecture map of current web/api/proxy/Tailscale/edge flows; local PoC
  single-image build and run against a throwaway volume/port.
- **B — compose/edge/D4 plan:** sandbox and slot compose variants, edge upstream changes, validation
  with no prod routing change.
- **C — rollout playbook:** prod cutover and rollback steps, explicitly operator-approved.
- **D — optional decommission** of the split containers later.

## Constraints

- Do not break the existing release install or the D3 publishing workflow.
- No prod cutover inside a looparr task; the task ends at sandbox validation and a written playbook.
- The sandbox-first workflow (`../workflow.md`) still governs every build and promotion.
- Tests: `dotnet test` stays green; add coverage for any new startup/branch logic. Record sandbox
  results and served-asset verification in `PROGRESS.md`.

## Done when

A single image builds and runs the full app locally and in the sandbox, the SPA/API/SignalR/cookie
behaviour is verified, slot and release compose variants are documented and validated, the rollback
story is written, and no production routing was changed by the task.
