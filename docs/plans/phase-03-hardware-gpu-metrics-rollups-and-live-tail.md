# Phase 03: Hardware & GPU Telemetry, Standalone `Lenser.Agent`, Rollups & Live Tail

> **Branch:** `feature/phase-03-hardware-gpu-metrics-rollups-and-live-tail`
> **Status:** `[~]` In Progress (`[ ]` Not Started | `[~]` In Progress | `[x]` Completed)
> **PRD Reference:** `docs/prd.md` — Sections 2, 3, 4.3, 4.5, 4.6, 5, 6 (Milestone 3)

---

## 1. Scope & Objectives
- Implement cross-platform CPU, RAM, container cgroup v2, `.NET` GC/ThreadPool, Disk, and Multi-Vendor GPU telemetry (`nvidia-smi` + Linux DRM sysfs) in `Lenser.Protocol` and wire scheduled sampling into `Lenser.AspNetCore`.
- Build standalone `Packages/dotnet/Lenser.Agent` (`TylerSmart.Lenser.Agent`) CLI tool + Docker image, and update `scripts/pack-local-sdks.ps1` and `.github/workflows/packages-publish.yml`.
- Add `MetricSample` and `MetricRollup` (`OneMinute` & `OneHour`) SQL Server entities + migration, `IMetricRollupService` + `MetricRollupBackgroundService`, `IHostService` + `HostsController`, `GET /api/telemetry/timeseries`, `GET /api/telemetry/search`, `RetentionService` TTL support, SignalR `/api/hubs/telemetry`, and `get_host_metrics` MCP tool.
- Build Angular interactive Overview SVG rollup charts, Hosts & GPU Fleet (`/hosts`, `/hosts/:id`), SignalR Live Tail (`/live-tail`), and `Cmd/Ctrl+K` Global Search dialog.
- Verify everything with unit, integration, Angular Vitest, and Playwright E2E tests (including `360px` mobile checks), pack all 4 SDKs, and merge `--no-ff` onto local `main`.

---

## 2. Step-by-Step Execution Checklist

- [ ] **Task 1: Cross-Platform Hardware, Container cgroup v2 & Multi-Vendor GPU Sampler + `Lenser.Agent`**
- [ ] **Task 2: Backend Entities (`MetricSample`, `MetricRollup`), EF Migration, Rollups, Hosts API, Global Search, SignalR Hub & MCP**
- [ ] **Task 3: Angular Overview Rollup Charts, Hosts & GPU Fleet UI, SignalR Live Tail & `Cmd/Ctrl+K` Global Search**
- [ ] **Task 4: Unit, Integration, Angular & Playwright E2E Verification + Pack All 4 SDKs**
- [ ] **Task 5: Local `main` Merge & Phase 04 Hand-Off**
