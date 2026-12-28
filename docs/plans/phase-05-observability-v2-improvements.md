# Phase 5: Lenser Observability v2 — Progress Tracker (`/goal`)

> **Goal:** Implement all 15 pitched improvements across the `.NET 10` backend, EF Core 10, `.NET` & `Angular` SDKs, MCP server, and `Angular 22` UI, backed by full unit, integration, Playwright E2E, and live visual verification.

---

## Workstream A — SDK Accuracy, Passive Security Hardening, & Live Bug Fixes (Items 1, 2, 4)

- [x] **A.1 True Span Start Timestamps & Waterfall Clock-Skew Guard (Item 1)**
  - [x] Stamp `HttpClient` and `EfCoreSql` spans with start wall-clock timestamp in `Packages/dotnet/Lenser.AspNetCore/LenserDiagnosticObserver.cs`
  - [x] Stamp `BrowserHttp` spans with request start ISO timestamp in `Packages/angular/lenser-angular/src/public-api.ts`
  - [x] Guard child `startOffsetMs >= parentStartOffsetMs` in `Data/Services/TelemetryQueryService.cs` (`BuildDepthOrderedWaterfall`)
- [x] **A.2 Configurable Path Capture, Non-`/api/` Passive Probes, Relay Hardening, & Error-Tee Streaming (Items 2 & 4)**
  - [x] Add `IncludedPathPrefixes`, `CaptureThreatProbesOutsideIncludedPaths`, and `AllowedBrowserRelayOrigins` to `LenserOptions`
  - [x] Add `ShouldExclude` overload capturing threat probes outside included paths passively while preserving existing overload
  - [x] Replace full `MemoryStream` response buffering with `LenserErrorTeeStream` (passthrough stream that only tees `>= 400` error bodies up to `MaxBodyChars`)
  - [x] Harden `HandleBrowserRelayAsync` (`512 KB` body limit, `Origin` allowlist check, `250`-item batch limit)
  - [x] Reduce `401` overview false positives in `GetOverviewAsync` + ensure `NotificationBellComponent` / `NotificationService` skip unread-count requests when unauthenticated
- [x] **A.3 Angular SDK Upgrades (`Packages/angular/lenser-angular/src/public-api.ts`) (Item 4)**
  - [x] Add `tracePropagationTargets` and `shouldPropagateTrace` guard on `traceparent` injection
  - [x] Collect INP via `PerformanceObserver` `'event'` timing & aggregate CLS cleanly
  - [x] Suppress duplicate `console.error` capture inside `LenserErrorHandler.handleError`
  - [x] Improve `hookClicks()` target selector resolution and avoid password/sensitive input leakage
  - [x] Rebuild Angular SDK (`npm run build:sdk`)
- [x] **A.4 Fix `/traces` `Min Duration (ms)` Crash (Item 4)**
  - [x] Handle numeric `signal<string | number | null>` safely in `TracesPageComponent.loadTraces`

---

## Workstream B — Schema Migration, Rollup/Cache Scaling, Synthetics, Endpoints, Releases, Alarms, & MCP v2 (Items 3, 7, 8, 9, 10, 11, 12, 13, 14)

- [x] **B.1 Core Enums, Entities, Configs & EF Core Migration (`Phase5ObservabilityV2`)**
  - [x] Extend `ObservabilityEnums.cs` (`GpuThermalThreshold`, `SyntheticMonitorDown`, `SslCertificateExpiring`, `AlarmIncidentResolved`, `SyntheticMonitorType`, `SyntheticCheckStatus`)
  - [x] Add `AutoResolve` & `AutoResolveConsecutiveHealthyChecks` to `AlarmRule`; `IsAutoResolved`, `ResolutionNote`, `ConsecutiveHealthyChecks` to `AlarmIncident`
  - [x] Add `AlarmSilenceWindow`, `SyntheticMonitor`, `SyntheticCheckResult`, `ApplicationRelease` entities, configs, `DbSet`s, and cleanup in `ApplicationService` / `HostService`
  - [x] Create, apply, and CSharpier-format `Phase5ObservabilityV2` migration
- [x] **B.2 Alarm Engine v2 (`AlarmService`, `AlarmsController`, `NotificationChannelService`) (Items 3 & 8)**
  - [x] Seed 3 new default rules (`GpuThermalThreshold`, `SyntheticMonitorDown`, `SslCertificateExpiring`) alongside existing 7
  - [x] Remove `TemperatureC` from `ResourceSaturation`, evaluate sustained window averages across `WindowMinutes`, and include GPU stats in `EvidenceJson`/`Summary`
  - [x] Evaluate `GpuThermalThreshold`, `SyntheticMonitorDown`, and `SslCertificateExpiring`
  - [x] Format `HeartbeatMissing` timestamps cleanly in summary text
  - [x] Enforce active `AlarmSilenceWindow` suppression
  - [x] Implement auto-resolution on recovery + recovery notification dispatch (`AlarmIncidentResolved`)
  - [x] Add bulk acknowledge/resolve and silence window endpoints in `AlarmsController`
- [x] **B.3 Rollup Scaling, SQL Trace Search, N+1 Detector, SourceMap Cache, & Storage MB (Items 6, 9, 10, 12)**
  - [x] Implement `SqlNPlusOneDetector` in `App.Core`
  - [x] Back `GetOverviewAsync` and `ApplicationService.MapApplicationDtosAsync` with `MetricRollups` + SQL aggregates
  - [x] Throttle on-demand `GetTimeSeriesAsync` rollup refresh via 15s `IMemoryCache` gate (bypassing when empty)
  - [x] Implement SQL-level `GroupBy(TraceId)` in `SearchTracesAsync` + N+1 flags + span-only trace inclusion
  - [x] Include `Exceptions` and `NPlusOneSuspects` in `GetTraceWaterfallAsync`
  - [x] Implement `GetEndpointLeaderboardAsync` and `GetReleasesAsync` + auto-record `ApplicationRelease` in `IngestionService`
  - [x] Expand `GlobalSearchAsync` to search Applications, Logs, Alarm Incidents, and Synthetic Monitors
  - [x] Cache parsed source maps in `SourceMapService` with invalidation on upload/delete
  - [x] Report SQL table sizes (`sys.dm_db_partition_stats`) and `/data/sourcemaps` disk footprint & orphan pruning in `RetentionService`
- [x] **B.4 Issues v2, Test Telemetry, Synthetic Monitors Vertical Slice, & MCP v2 (Items 7, 11, 13, 14)**
  - [x] Add `SourceRole`/`SortBy` filters, `OccurrenceHistory` buckets, and bulk status update on `IssueService` / `IssuesController`
  - [x] Add `POST /api/applications/{id}/test-telemetry` endpoint
  - [x] Build `ISyntheticMonitorService`, `SyntheticMonitorService` (`mock://`, HTTP/TLS cert expiry, TCP), `SyntheticsController`, and `SyntheticMonitorBackgroundService`
  - [x] Upgrade `LenserMcpTools` (`from`/`to`/`sourceRole` filters + `get_security_radar`, `get_application_timeseries`, `get_endpoint_leaderboard`, `list_synthetic_monitors`, `acknowledge_alarm_incident`, `resolve_alarm_incident`)

---

## Workstream C — Triage UI Overhaul (Items 5, 6, 7, 8, 12, 13, 14)

- [x] **C.1 Explorer: Structured Log Drawer, Scoped Filters, Request Copy, & Endpoints Tab (Items 5 & 12)**
  - [x] Create `LogDetailDialogComponent` with parsed `PropertiesJson`, filter chips, and Copy JSON
  - [x] Add 1-click Copy buttons in `RequestDetailDialogComponent`
  - [x] Scope Explorer filters per active tab, add `SourceRole` filter, add **Endpoints** leaderboard tab, fix Dashboard `Recent Structured Logs -> View All` link, fix wrapping/stacking CSS
- [x] **C.2 Trace Waterfall Supercharge (Items 6 & 13)**
  - [x] Display N+1 SQL suspects card + span highlighting, correlated exception pins, SQL pretty-print + Copy, HttpClient status pills, red Error/Critical log badges, Span log filter toggle, and **Copy AI Debug Brief**
  - [x] Show `N+1` chip on `/traces` rows
- [x] **C.3 Issue Detail & Bulk Triage (Items 7 & 13)**
  - [x] Add occurrence `< Prev | X of N | Next >` switcher, metadata grid, **Inspect HTTP Request**, **In-App Only** toggle, Inner Exceptions chain, occurrence frequency bar chart, and **Copy AI Debug Brief**
  - [x] Add selection checkboxes, bulk status actions, `SourceRole` filter, and `SortBy` on `/issues`
- [x] **C.4 Actionable Alarms, Evidence Links, Bulk Actions, & Silence Windows (Items 3 & 8)**
  - [x] Render clickable evidence links (`Open Trace`, `View Issue`, `View Host`, `Inspect IP`, `View Monitor`) and `Auto-resolved` pill/note on `/alarms`
  - [x] Add bulk Acknowledge/Resolve and **Silences / Maintenance** tab
  - [x] Update `AlarmRuleDialogComponent` for new rule types and auto-resolve options
- [x] **C.5 Security Radar Pivots & Edge Blocklist Export (Item 14)**
  - [x] Make IPs, paths, and threat tags clickable pivots into `/explorer`
  - [x] Create `BlocklistExportDialogComponent` (Plain IPs, Nginx, Caddy, Cloudflare WAF)

---

## Workstream D — New Differentiator Views, Onboarding, & Shell/Chart Ergonomics (Items 3, 10, 11, 12, 14, 15)

- [x] **D.1 Synthetic Uptime & SSL Monitors UI (`/monitors`, Item 11)**
  - [x] Create `SyntheticsService`, `MonitorsPageComponent`, `MonitorDialogComponent`, `MonitorDetailPageComponent`, routes, and nav links
- [x] **D.2 Dashboard Release Markers, Top Endpoints, & Host GPU Thermal Charts (Items 3 & 12)**
  - [x] Add Chart.js `markers` plugin & fix mobile X-axis tick density / `0` origin overlap + `12:00 AM` formatting in `TelemetryChartComponent` & `DashboardComponent`
  - [x] Add **Top Endpoints by Impact** card, equalize app card heights, and fix singular/plural copy
  - [x] Add GPU Temp/Power history chart, thermal highlights, `Stream Live` label clarity, and Copy buttons on `Lenser.Agent` snippets
- [x] **D.3 Onboarding Snippets, `"Send Test Telemetry"`, & Storage Inspector MB (Items 10 & 14)**
  - [x] Fix `IngestionKeyDialogComponent` initial input focus, add tabbed snippets (`.NET`, `Angular`, `Source Maps CI`, `Lenser.Agent`), and **"Send Test Telemetry"** action
  - [x] Add **"Send Test Telemetry"** and self-monitor callout on `ApplicationsPageComponent`
  - [x] Display DB table sizes (MB), total DB size, and source-map disk footprint in `SettingsPageComponent`
- [x] **D.4 Live Tail Noise Control, Shell Context Bar & Nav Badges, & Dark Toast Contrast (Item 15)**
  - [x] Add `Include Host Metrics` toggle on `LiveTailPageComponent`
  - [x] Add Environment selector, Custom Range option, conditional Context Bar hiding on global config routes, and `Issues`/`Alarms` nav count badges in `AppShellComponent`
  - [x] Fix dark-theme `MatSnackBar` surface/text contrast tokens and pluralization across UI

---

## Workstream E — Automated Verification, Formatting, & Live Visual Audit

- [x] **E.1 Expand Unit, Integration, Angular, & Playwright E2E Test Suites**
  - [x] Add/update `Core.UnitTests`, `Infrastructure.UnitTests`, `API.IntegrationTests`, `Client` `.spec.ts`, and `Phase5ObservabilityV2E2ETests.cs`
- [x] **E.2 Formatting, Linting & Builds**
  - [x] `dotnet csharpier format .` & `dotnet build App.slnx`
  - [x] `Client/`: `npm run build:sdk`, `npm run lint`, `npm run format:check`, `npm test -- --watch=false`, `npm run build:production`
- [x] **E.3 Full `.NET` Test Suite Execution (All 4 Projects Green)**
  - [x] `Tests/Core.UnitTests/App.Core.UnitTests.csproj`
  - [x] `Tests/Infrastructure.UnitTests/App.Infrastructure.UnitTests.csproj`
  - [x] `Tests/API.IntegrationTests/App.API.IntegrationTests.csproj`
  - [x] `Tests/Client.E2ETests/App.Client.E2ETests.csproj`
- [x] **E.4 Live Browser Visual & Geometric Verification (`1440px` & `360px`, Light & Dark)**
  - [x] Verify rendered UI, `1:1` circular buttons, chart axes, zero horizontal overflow, and zero console/5xx errors
