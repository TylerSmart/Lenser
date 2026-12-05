# Product Requirements Document (PRD): Lenser

**Lenser** is a self-hosted Application Insights and Sentry-style observability platform built on **.NET 10**, **Entity Framework Core 10 (SQL Server 2022)**, and **Angular 22 (Material 3)**, paired with zero-touch client SDKs for **ASP.NET Core (`.NET 10`)** and **Angular (`22+`)** plus a lightweight standalone **Host & GPU Metrics Agent** (`Lenser.Agent`).

> [!NOTE]
> **Document Scope:** This PRD defines the functional requirements, SDK contracts, domain model, alarm engine, and 4-milestone roadmap for **Lenser**, designed for self-hosted Docker and TrueNAS Scale deployment.

---

## 1. Executive Summary & Product Vision

**Lenser** brings unified application telemetry, distributed request waterfalls, exception issue triage, host/GPU resource monitoring, and passive security threat detection into a single self-hosted web application—without heavy multi-container stacks or invasive code rewrites across your apps.

### Four Core Pillars

1. **Zero-Refactor Drop-In Instrumentation:**
   - Install `TylerSmart.Lenser.AspNetCore` in a `.NET` API, add a single `builder.AddLenser();` call, and configure `Lenser:Endpoint` + `Lenser:IngestionKey` in `appsettings.json`.
   - Install `@tylersmart/lenser-angular` in an `Angular` app and register `provideLenser()` + `lenserInterceptor` in `app.config.ts`.
   - Automatically captures structured logs, unhandled exceptions, inbound HTTP requests (with redacted headers and smart safe body capture), outbound `HttpClient` calls, EF Core SQL spans, Angular browser errors/console output/Web Vitals, and host/GPU performance metrics with zero changes to existing application calls.
2. **Full End-to-End W3C Distributed Tracing & Sentry-Style Issue Triage:**
   - Correlate Angular HTTP calls (`traceparent` header) $\rightarrow$ `.NET` inbound requests $\rightarrow$ structured logs, exceptions, outbound `HttpClient` calls, and EF Core SQL queries in one interactive **Trace Waterfall**.
   - Deduplicate exceptions into fingerprinted **Exception Issues** (`Open`, `Resolved`, `Ignored`, and automatic `Regressed` reopening on newer app versions) with **Angular Source Map (`.js.map`)** stack trace unminification.
3. **Unified Process, Container, Host & GPU Performance:**
   - Sample CPU, RAM, container cgroup limits, .NET GC/ThreadPool counters, Disk utilization, and GPU compute/VRAM/temperature/power inside `Lenser.AspNetCore` **and** on non-.NET machines (dedicated GPU/Ollama boxes, TrueNAS hosts) via the standalone `Lenser.Agent`.
4. **Passive Security Radar, Pre-Seeded Alarms & AI-Ready MCP Server:**
   - Detect exploit scanners, SQLi/XSS/traversal probes, `401`/`403` brute-force bursts, `5xx` error spikes, latency regressions, resource saturation, and missing heartbeats (**strictly passive observation & alerting—never blocking or altering traffic in SDK middleware**).
   - Notify via `WhereHouse`-compatible channels (`ntfy`, `Slack Webhook`, `Pushover`, `SMTP Email`) plus live SignalR alerts, and expose live telemetry and triage tools over `/api/mcp` for coding agents like Antigravity.

---

## 2. Tenancy, Operating Context & Monorepo Package Strategy

| Persona / Actor | Primary Surfaces | Key Workflows |
| :--- | :--- | :--- |
| **Self-Hosted Developer / Operator** | **Desktop Browser & Mobile Phone (PWA)** | Monitoring all instrumented `.NET` + `Angular` apps and LAN servers, inspecting trace waterfalls, triaging exception issues, reviewing threat radar events, and receiving/acknowledging real-time alarms. |
| **Instrumented `.NET` & `Angular` Apps** | **SDKs (`Lenser.AspNetCore`, `@tylersmart/lenser-angular`)** | Shipping batched telemetry passively over HTTPS/same-origin relay with bounded non-blocking queues and zero impact on host app latency or availability. |
| **Bare-Metal / LAN Hosts (`Ollama`, NAS)** | **Standalone `Lenser.Agent` (CLI / Docker)** | Streaming CPU, RAM, Disk, and multi-GPU telemetry + heartbeats from non-.NET hosts. |
| **AI Coding Assistants (MCP Clients)** | **`/api/mcp` Streamable HTTP** | Querying live exceptions, trace waterfalls, logs, host metrics, and alarm incidents during active debugging sessions and marking issues resolved. |

### Operating & Tenancy Decisions

- **Single-Tenant Self-Hosted Access:** Because Lenser is self-hosted, any authenticated user on the instance has full access to all monitored applications, ingestion keys, host nodes, logs, traces, exception issues, alarm rules, and notification channels. No workspace switching, multi-tenant isolation, or per-resource permission checks are required; `IAuditable` still preserves per-user attribution on configuration and issue triage actions.
- **Standard 2-Container Stack:** Lenser runs strictly as `lenser-api` (`58417:8080`) + `lenser-sqlserver` (SQL Server 2022) behind a local HTTPS reverse proxy (Nginx Proxy Manager, Caddy, Traefik, or Cloudflare Tunnel) on Docker / TrueNAS Scale—requiring zero external ClickHouse, Elasticsearch, Redis, or Prometheus containers.
- **Built-In Self-Monitoring ("Dogfooding"):** On startup, Lenser seeds a built-in `"Lenser"` system `Application` (`IsSystemSelfMonitor = true`) and monitors its own `.NET` API and `Angular` SPA out of the box, enforcing strict **anti-recursion exclusions** so `/api/ingest/*`, `/api/_lenser/*`, `/api/hubs/*`, and outbound `NotificationDispatcher` requests are never re-ingested.
- **Monorepo Layout & GitHub Packages Publishing:**
  - Root `FullStackTemplate` `App.*` folders and namespaces (`API/`, `Client/`, `Core/`, `Data/`, `Infrastructure/`, `Tests/`, `App.slnx`) remain intact for clean `scripts/merge-template.ps1` upstream syncs.
  - Publishable packages live under `Packages/`:
    - `Packages/dotnet/Lenser.Protocol` (`TylerSmart.Lenser.Protocol`) — zero-dependency wire DTOs, W3C `traceparent` helpers, redaction, and passive threat-tagger primitives.
    - `Packages/dotnet/Lenser.AspNetCore` (`TylerSmart.Lenser.AspNetCore`) — zero-touch ASP.NET Core SDK.
    - `Packages/dotnet/Lenser.Agent` (`TylerSmart.Lenser.Agent`) — standalone cross-platform host & GPU metrics daemon/CLI (`dotnet tool` + `ghcr.io/tylersmart/lenser-agent` Docker image).
    - `Packages/angular/lenser-angular` (`@tylersmart/lenser-angular`) — Angular 22+ SDK built with `ng-packagr`.
  - Packages publish to **GitHub Packages** (`nuget.pkg.github.com/TylerSmart` and `npm.pkg.github.com`) via `.github/workflows/packages-publish.yml`, paired with `scripts/pack-local-sdks.ps1` outputting `.nupkg` and `.tgz` artifacts into `./artifacts/packages/` for offline local development testing.

---

## 3. Domain Model & Core Entities

```mermaid
erDiagram
    USER ||--o{ PERSONAL_ACCESS_TOKEN : "mints for /api/mcp"
    APPLICATION ||--o{ INGESTION_KEY : "authenticates via"
    APPLICATION ||--o{ HOST_NODE : "runs on"
    APPLICATION ||--o{ INBOUND_REQUEST_EVENT : "receives"
    APPLICATION ||--o{ DEPENDENCY_SPAN : "emits"
    APPLICATION ||--o{ LOG_ENTRY : "writes"
    APPLICATION ||--o{ EXCEPTION_ISSUE : "groups"
    APPLICATION ||--o{ SOURCE_MAP_ARTIFACT : "resolves TS frames"
    APPLICATION ||--o{ METRIC_SAMPLE : "records raw"
    APPLICATION ||--o{ METRIC_ROLLUP : "aggregates 1m/1h"
    APPLICATION ||--o{ ALARM_RULE : "evaluates"
    HOST_NODE ||--o{ METRIC_SAMPLE : "reports"
    HOST_NODE ||--o{ METRIC_ROLLUP : "rolls up"
    HOST_NODE ||--o{ ALARM_RULE : "monitors"
    EXCEPTION_ISSUE ||--o{ EXCEPTION_OCCURRENCE : "contains"
    INBOUND_REQUEST_EVENT ||--o{ EXCEPTION_OCCURRENCE : "correlates"
    ALARM_RULE ||--o{ ALARM_INCIDENT : "triggers"
    NOTIFICATION_CHANNEL ||--o{ NOTIFICATION_DELIVERY_LOG : "records delivery"
```

### Core Entity Contracts (`App.Data.Entities`)

- **`Application` (`IAuditable`):** `Name`, `Slug`, `Environment` (`Production`, `Staging`, `Development`), `Description`, `IsSystemSelfMonitor`, optional per-app retention override days (`LogRetentionDays`, `RequestRetentionDays`, `IssueRetentionDays`), `LastSeenAt`, and cached health status summary.
- **`IngestionKey` (`IAuditable`):** `ApplicationId`, `Name`, `KeyType` (`BackendOrRelay`, `PublicBrowser`), `KeyPrefix` (`lns_in_...`), `KeyHash` (SHA-256), `AllowedOrigins` (comma-separated origin allowlist for direct browser ingestion), `RateLimitRps`, `RevokedAt`, `LastUsedAt`.
- **`HostNode` (`IAuditable`):** `ApplicationId` (nullable for standalone bare-metal/LAN hosts), `HostName`, `InstanceId`, `Role` (`DotNetApi`, `HostAgent`), `OsDescription`, `Architecture`, `CpuModel`, `LogicalCores`, `TotalMemoryMb`, `GpuSummaryJson` (detected GPUs + total VRAM), `SdkVersion`, `LastHeartbeatAt`, `IsOnline`.
- **`InboundRequestEvent`:** W3C `TraceId` (32-hex), `SpanId` (16-hex), `ParentSpanId`, `ApplicationId`, `HostNodeId`, `Timestamp`, `Method`, `RouteTemplate`, `Path`, `QueryString`, `StatusCode`, `DurationMs`, `ClientIp` (resolved cleanly through `ForwardedHeaders` / `X-Forwarded-For` / `CF-Connecting-IP`), `UserAgent`, `AuthenticatedUserId`, `RequestHeadersJson` (redacted), `ResponseHeadersJson` (redacted), `RequestBody` (truncated/redacted), `ResponseBody` (captured on `>= 400` by default, truncated/redacted), `RequestSizeBytes`, `ResponseSizeBytes`, `IsBodyTruncated`, `ThreatTags` (`None`, `DotEnvProbe`, `VcsProbe`, `CmsAdminProbe`, `PathTraversal`, `SqlInjectionSuspect`, `XssSuspect`, `ScannerUserAgent`, `AuthFailure`).
- **`DependencySpan`:** `TraceId`, `SpanId`, `ParentSpanId`, `ApplicationId`, `SpanKind` (`HttpClient`, `EfCoreSql`, `BrowserHttp`, `BrowserNavigation`), `Target` (remote host or database name), `OperationName` (HTTP method+route, SQL command summary, or route path), `DurationMs`, `StatusCode`, `Success`, `MetadataJson`, `Timestamp`.
- **`LogEntry`:** `ApplicationId`, `HostNodeId`, `SourceRole` (`DotNetApi`, `AngularClient`, `HostAgent`), `Level` (`Trace`, `Debug`, `Information`, `Warning`, `Error`, `Critical`), `Category`, `Message`, `MessageTemplate`, `PropertiesJson`, `TraceId`, `SpanId`, `AppVersion`, `Timestamp`.
- **`ExceptionIssue` (`IAuditable`) & `ExceptionOccurrence`:**
  - `ExceptionIssue`: Deduplicated per `(ApplicationId, FingerprintHash)` computed from `ExceptionType` + normalized top in-app stack frames; tracks `Status` (`Open`, `Resolved`, `Ignored`), `ResolvedInVersion`, `RegressionCount` (auto-reopens as `Open` + flags regression and fires an alarm if seen in a version newer than `ResolvedInVersion` or after resolution), `OccurrenceCount`, `FirstSeenAt`, `LastSeenAt`, `LastSeenVersion`.
  - `ExceptionOccurrence`: Linked to `ExceptionIssueId`, `TraceId`, `InboundRequestId?`, `SourceRole`, `Message`, raw `StackTrace`, `ResolvedFramesJson` (source-map unminified frames + surrounding source context), `InnerExceptionsJson`, `BreadcrumbsJson` (recent Angular clicks/routes/logs or backend log context), `RequestPath` / `BrowserUrl`, `ClientIp`, `UserAgent`, `AppVersion`, `Timestamp`.
- **`SourceMapArtifact` (`IAuditable`):** `ApplicationId`, `AppVersion`, `MinifiedFilePath`, `Sha256Hash`, `StoragePath` (persisted on `/data/sourcemaps` volume), `UploadedAt`.
- **`MetricSample` & `MetricRollup`:**
  - Short-lived `MetricSample` + pre-aggregated `MetricRollup` (`Granularity` = `OneMinute` | `OneHour`) storing `CpuPercent`, `ProcessCpuPercent`, `RamUsedMb`, `RamTotalMb`, `RamPercent`, `GcHeapMb`, `Gen0Collections`, `Gen1Collections`, `Gen2Collections`, `ThreadPoolQueueLength`, `DiskUsedPercent`, `GpuMetricsJson` (per-GPU index, name, utilization %, VRAM used/total MB & %, temperature °C, power draw W), plus HTTP request throughput, `4xx`/`5xx` counts, `P50`/`P95`/`P99` latency ms, and Browser Core Web Vitals (`LcpMs`, `InpMs`, `ClsScore`).
- **`AlarmRule` (`IAuditable`), `AlarmIncident` (`IAuditable`), `NotificationChannel` (`IAuditable`) & `NotificationDeliveryLog`:**
  - `AlarmRule`: `ApplicationId?`, `HostNodeId?`, `Name`, `RuleType`, `Severity` (`Info`, `Warning`, `Critical`), `ThresholdValue`, `WindowMinutes`, `CooldownMinutes`, `IsBuiltInDefault`, `IsEnabled`.
  - `AlarmIncident`: `AlarmRuleId`, `ApplicationId?`, `HostNodeId?`, `DeduplicationKey`, `Status` (`Triggered`, `Acknowledged`, `Resolved`), `Title`, `Summary`, `EvidenceJson` (sample `TraceId`, offending `ClientIp`, metric peak), `TriggeredAt`, `AcknowledgedAt`, `AcknowledgedByUserId`, `ResolvedAt`.
  - `NotificationChannel` & `NotificationDeliveryLog`: Exact `WhereHouse` channel parity (`Ntfy = 0`, `SlackWebhook = 1`, `Pushover = 2`, `SmtpEmail = 3`, `EndpointUrl`, `AccessTokenOrKey`, `RecipientOrUserKey`, `SmtpHost`, `SmtpPort`, `SmtpUsername`, `SmtpFromAddress`, `SmtpUseSsl`, `MinSeverity`, `EnableScheduledDigest`, `DigestDayOfWeek`, `DigestHourUtc`, `Test Notification` endpoint, and deterministic `mock://` / `.example` / `.invalid` simulation support in `NotificationDispatcher`).

---

## 4. Functional Requirements & Business Logic

### 4.1 Zero-Touch `.NET` SDK (`TylerSmart.Lenser.AspNetCore`)

- **One-Line Installation & Registration:**
  - Call `builder.AddLenser();` in `Program.cs` (or bind `Lenser` config section in `appsettings.json` with `Endpoint` and `IngestionKey`).
  - Uses `IStartupFilter` to auto-wire middleware early in the pipeline (capturing true status codes, latency, and unhandled exceptions without manual `app.Use...()` calls).
  - **Safe No-Op Guarantee:** When `Lenser:Endpoint` or `Lenser:IngestionKey` is absent (e.g., unit/integration tests or local dev before configuring), `AddLenser()` becomes a zero-overhead no-op and never throws or blocks host startup.
- **Unified Log Capture (Serilog + `ILogger` Deduplication):**
  - Registers both a `Serilog.Core.ILogEventSink` (auto-discovered by `FullStackTemplate`'s `.ReadFrom.Services(services)`) and a standard `Microsoft.Extensions.Logging.ILoggerProvider`.
  - Automatically suppresses duplicate `ILoggerProvider` emission when the Serilog sink is active so log records are never double-ingested.
- **Smart Safe Defaults for Inbound Requests & Body Capture:**
  - Captures method, route template, path, query string, status code, duration (`ms`), `ClientIp` (honoring `ForwardedHeaders`, `X-Forwarded-For`, `CF-Connecting-IP`), and `UserAgent`.
  - Captures text/JSON/form request bodies up to `32 KB` (automatically skipping binary payloads, multipart file uploads, and streaming responses), and captures response bodies on `>= 400` status codes by default (configurable).
  - Automatically redacts sensitive headers (`Authorization`, `Cookie`, `Set-Cookie`, `X-Api-Key`, `Proxy-Authorization`) and secret JSON keys (`password`, `secret`, `token`, `apiKey`, `clientSecret`, `refreshToken`, etc.) before enqueueing.
- **Distributed Trace Waterfall Hooks:**
  - Subscribes via `DiagnosticListener` / `ActivitySource` to capture outbound `HttpClient` calls (automatically injecting W3C `traceparent` headers) and EF Core `Microsoft.EntityFrameworkCore.Database.Command.*` SQL spans (with parameter-redacted SQL text and execution duration), plus unhandled exceptions caught by `UseExceptionHandler()` / `IExceptionHandlerPathFeature`.
- **Hybrid Browser Relay (`/api/_lenser/ingest`):**
  - Exposes a lightweight relay endpoint on the instrumented `.NET` API so its paired Angular SPA sends browser telemetry same-origin—eliminating CORS configuration, bypassing client ad-blockers, and requiring only a single `IngestionKey` in backend config.
- **Non-Blocking Bounded Batch Shipper:**
  - Buffers telemetry in a bounded `Channel<T>` (drop-oldest on saturation) flushed asynchronously in batches with exponential backoff. Telemetry shipping errors are swallowed/throttled internally and **never** fail host application requests.

### 4.2 Zero-Touch Angular SDK (`@tylersmart/lenser-angular`)

- **Minimal Setup (`app.config.ts`):**
  - Register `provideLenser()` and add `lenserInterceptor` to `provideHttpClient(withInterceptors([...]))`.
  - **Hybrid Mode Default:** Automatically posts to same-origin `/api/_lenser/ingest` unless configured with explicit direct-mode `{ endpoint, ingestionKey }` (authenticated against `IngestionKey.AllowedOrigins` on the Lenser server for standalone SPAs).
- **Automatic Client Capture:**
  - Hooks Angular `ErrorHandler`, `window.onerror`, and `window.onunhandledrejection`.
  - Wraps `console.warn` / `console.error` safely (with anti-recursion guards and configurable minimum log level).
  - Records Angular `Router` navigation timings, a rolling buffer of the last 25 breadcrumbs (clicks, route transitions, HTTP calls, console logs) attached to every error occurrence, and Core Web Vitals (`LCP`, `INP`, `CLS`).
  - Generates W3C `traceparent` headers on outbound `/api/*` requests so browser requests stitch seamlessly onto `.NET` server traces, and flushes pending batches on `pagehide` / `visibilitychange` via `navigator.sendBeacon` or `fetch(..., { keepalive: true })`.

### 4.3 Hardware & GPU Performance Tracking (`Lenser.AspNetCore` + `Lenser.Agent`)

- **Built-In `.NET` Host & Process Metrics:**
  - Samples process CPU %, system CPU %, physical RAM used/total, container cgroup v2 CPU/memory limits (when running in Docker), .NET GC heap + Gen0/1/2 collections + ThreadPool queue length, and disk utilization.
- **Multi-Vendor GPU Telemetry:**
  - Queries NVIDIA GPUs via `nvidia-smi` / NVML on Linux and Windows (compute %, VRAM used/total MB, temperature °C, power draw W), with secondary support for Windows DXGI/PerformanceCounters and Linux `/sys/class/drm` sysfs, gracefully degrading when no GPU is present.
- **Standalone `Lenser.Agent`:**
  - Lightweight cross-platform worker packaged as a `dotnet tool` and `ghcr.io/tylersmart/lenser-agent` container for non-.NET machines (dedicated GPU/Ollama servers, TrueNAS hosts) reporting host + GPU metrics and heartbeats on a configurable interval.

### 4.4 Passive Security Radar & Pre-Seeded Default Alarm Pack

> [!IMPORTANT]
> **Strict Passive Security Invariant:** Lenser's threat tagging and security alarms are **100% passive**. `Lenser.AspNetCore` middleware **must never** block, drop, rate-limit, or alter host application HTTP responses.

- **Pre-Seeded (Toggleable & Tunable) Default Alarm Pack:**
  1. **Exploit / Scanner Probe Burst:** Flags `.env`, `.git`, `/wp-admin`, `/phpmyadmin`, `../` path traversal, SQLi, XSS, and known scanner `User-Agent` signatures per IP (`ThreatTags`).
  2. **Auth Brute-Force / Credential Stuffing:** Detects `401` / `403` bursts per `ClientIp` or targeting `/api/auth/*`.
  3. **HTTP `5xx` Error Spike:** Triggers when `5xx` rate or count exceeds threshold within a rolling window.
  4. **New or Regressed Unhandled Exception:** Fires immediately when a new `ExceptionIssue` fingerprint appears or a `Resolved` issue regresses.
  5. **High P95 Endpoint Latency:** Triggers when endpoint or app `P95` latency exceeds threshold (e.g., `> 2000 ms` over 5 minutes).
  6. **CPU / RAM / GPU VRAM or Temp / Disk Saturation:** Triggers when sustained host/container/GPU metrics cross configured warning/critical thresholds.
  7. **Heartbeat Missing (App or Host Offline):** Fires when an active `Application` or `HostNode` misses heartbeats beyond threshold (e.g., `> 2 minutes`).
- **Alert Hygiene & Delivery:**
  - Enforces per-rule `DeduplicationKey` and `CooldownMinutes` so noisy spikes trigger clean incidents (`Triggered` $\rightarrow$ `Acknowledged` $\rightarrow$ `Resolved`) rather than notification storms.
  - Dispatches notifications across **ntfy**, **Slack Webhook**, **Pushover**, and **SMTP Email** (supporting real-time alerts, scheduled health digests, and deterministic `mock://` / `.example` / `.invalid` test simulation) plus real-time **SignalR** in-app alert banners.

### 4.5 SQL Server Batch Ingestion, Rollups & Configurable TTL Retention

- **High-Throughput Batched Ingestion:** `POST /api/ingest` validates the `X-Lenser-Key` (`IngestionKey`) and writes batches cleanly via bulk/batched inserts without blocking API threads.
- **Rollup Aggregation Worker:** Background worker computes `OneMinute` and `OneHour` `MetricRollup` buckets so dashboard charts render instantaneously across `15m` to `90d` ranges.
- **Configurable TTL Retention Engine:**
  - Defaults: **`14 days`** for raw `LogEntry` and `DependencySpan` rows, **`30 days`** for `InboundRequestEvent` and `ExceptionOccurrence` rows, and **`90 days`** for grouped `ExceptionIssue`, `AlarmIncident`, and `MetricRollup` rows—editable globally and per-`Application` in Settings UI.
  - Background purge worker executes chunked `DELETE TOP (N)` batches to avoid SQL Server transaction log bloat, paired with a Storage Inspector UI and 1-click **"Purge Expired Now"** action.

### 4.6 Embedded MCP Server (`/api/mcp`), Live Tail & Source Maps

- **Embedded MCP Server (`/api/mcp`):** Authenticated via `pat_...` Personal Access Tokens (`PersonalAccessTokenAuthenticationHandler`), exposing tools so AI coding agents can debug live issues directly:
  - `list_applications`, `get_application_health`
  - `list_exception_issues`, `get_exception_issue_detail`, `update_issue_status`
  - `search_logs`, `search_inbound_requests`, `get_trace_waterfall`
  - `get_host_metrics`, `list_alarm_incidents`
- **SignalR Live Tail (`/api/hubs/telemetry`):** Real-time streaming console for incoming logs, requests, exceptions, and alarm state transitions filtered by application, environment, level, or search query.
- **Angular Source Map Resolution (`POST /api/sourcemaps`):** CI/build upload endpoint storing `.js.map` artifacts per `(ApplicationId, AppVersion)` on `/data/sourcemaps` so minified Angular stack frames resolve automatically to original TypeScript file paths, line/column numbers, and code snippets.

---

## 5. UX & Responsive Design Principles

| Surface / Workflow | Mobile UX Priority (`360px+` — Incident Triage on Phone) | Desktop / Tablet UX Priority (Deep-Dive Observability) |
| :--- | :--- | :--- |
| **Navigation & Global Context** | Bottom navigation bar (`Overview`, `Issues`, `Logs & Requests`, `Hosts`, `Alarms`) + compact app & time-range selector bar. | Collapsible left navigation rail + persistent **Application & Environment Switcher**, Time-Range Picker (`Live`, `15m`, `1h`, `6h`, `24h`, `7d`, `30d`, `90d`), and `Cmd/Ctrl + K` global search (`TraceId`, `ClientIp`, route, exception). |
| **Incident & Issue Triage** | Thumb-friendly incident cards from `ntfy`/`Pushover` deep links with 1-tap `Acknowledge` / `Resolve` / `Ignore` and clean wrapped stack frames. | Split-pane issue inbox with occurrence sparklines, breadcrumb timeline, unminified TypeScript source context, and HTTP request/header/body inspector. |
| **Trace Waterfall & Live Tail** | Horizontally scrollable/collapsible span rows with duration badges and zero horizontal page overflow. | Interactive multi-tier waterfall timeline (`Browser` $\rightarrow$ `.NET API` $\rightarrow$ `EF Core SQL` / `HttpClient`) synchronized with correlated log entries and SignalR Live Tail stream. |

---

## 6. Phased Delivery Roadmap

```mermaid
flowchart LR
    M1["Milestone 1: Core Collector, Apps & Keys, Logs/Requests/Traces & Retention"] --> M2["Milestone 2: Zero-Touch .NET & Angular SDKs, Issue Grouping & Source Maps"]
    M2 --> M3["Milestone 3: Host & GPU Metrics, Lenser.Agent, Rollups & Live Tail"]
    M3 --> M4["Milestone 4: Passive Threat Radar, Default Alarms, Notifications & MCP"]
```

- **Milestone 1 — Core Collector, Applications & Keys, Trace Explorer, Retention & Self-Monitoring:**
  - Replace starter `Todo` slice; implement `Application` & `IngestionKey` CRUD (`lns_in_...`), batched `POST /api/ingest` pipeline, `InboundRequestEvent` / `DependencySpan` / `LogEntry` storage, end-to-end W3C **Trace Waterfall** UI, Request/Log Explorer with redacted header & body viewer, configurable TTL retention worker + Storage Inspector, and built-in `"Lenser"` self-monitoring with anti-recursion guards.
- **Milestone 2 — Zero-Touch `.NET` & `Angular` SDK Packages, Issue Grouping & Source Maps:**
  - Build `Packages/dotnet/Lenser.Protocol`, `Packages/dotnet/Lenser.AspNetCore` (`IStartupFilter`, Serilog + `ILogger` dedupe, `DiagnosticListener` HTTP/EF spans, safe body/redaction capture, `/api/_lenser/ingest` hybrid relay), and `Packages/angular/lenser-angular` (`provideLenser()`, `lenserInterceptor`, breadcrumbs, Core Web Vitals, beacon flush); implement Sentry-style `ExceptionIssue` fingerprinting + auto-regression reopening, `POST /api/sourcemaps` unminification, `.github/workflows/packages-publish.yml` (GitHub Packages), and `scripts/pack-local-sdks.ps1`.
- **Milestone 3 — Hardware & GPU Telemetry, Standalone `Lenser.Agent`, Rollups & Live Tail:**
  - Implement cross-platform CPU, RAM, container cgroup, .NET GC/ThreadPool, Disk, and NVIDIA/DXGI/DRM GPU metrics in `Lenser.AspNetCore` and standalone `Packages/dotnet/Lenser.Agent` (CLI tool + Docker container); build `1m`/`1h` `MetricRollup` worker, interactive Overview/Host/GPU dashboards, and SignalR `/api/hubs/telemetry` **Live Tail** console.
- **Milestone 4 — Passive Security Radar, Default Alarms, Notification Engine & Embedded MCP:**
  - Implement passive request `ThreatTags` classification & Security Radar view, pre-seeded 7-rule Default Alarm Pack with cooldowns & deduplication, `WhereHouse`-compatible `NotificationChannel` (`ntfy`, `Slack`, `Pushover`, `SMTP` + Health Digests + `mock://` simulation), in-app SignalR alert feed, and embedded `/api/mcp` observability tools for AI coding agents.
