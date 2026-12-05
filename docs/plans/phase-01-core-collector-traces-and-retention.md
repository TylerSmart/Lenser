# Phase 01: Core Collector, Applications & Keys, Traces, Explorer, Retention & Self-Monitoring

> **Branch:** `feature/phase-01-core-collector-traces-and-retention`
> **Status:** `[~]` In Progress (`[ ]` Not Started | `[~]` In Progress | `[x]` Completed)
> **PRD Reference:** `docs/prd.md` — Sections 2, 3, 4.4–4.6, 5, 6 (Milestone 1)
> **Target Execution:** Execute Task 1 -> Task 4 sequentially and merge to local `main` when 100% green.

---

## 1. Scope & Objectives
- Remove the starter `Todo` vertical slice (`Core/Todos`, `Data/Entities/TodoItem`, `Data/Services/TodoService`, `API/Controllers/TodosController`, `API/Mcp/TodoMcpTools`, Angular `todo` models/services/dialog, and `TodoIntegrationTests`).
- Implement `Application` & `IngestionKey` (`lns_in_...`) CRUD and key lifecycle management.
- Implement batched `POST /api/ingest` pipeline with key validation, `PublicBrowser` origin checks, per-key `RateLimitRps`, `TelemetryRedactor` (header/JSON/query/body redaction & 32 KB truncation), passive `ThreatTagClassifier`, and `HostNode` upsert.
- Implement `InboundRequestEvent`, `DependencySpan`, and `LogEntry` storage, query service (`ITelemetryQueryService`), and end-to-end W3C **Trace Waterfall** assembly.
- Implement configurable TTL Retention (`IRetentionService`) with chunked batch purge (`RetentionPurgeBackgroundService`) and Storage Inspector UI.
- Implement built-in `"Lenser"` self-monitoring (`IsSystemSelfMonitor = true`) with strict anti-recursion (`LenserSuppressionScope` + path exclusions), `SelfMonitoringMiddleware`, `SelfMonitoringSerilogSink`, and `SelfMonitorBackgroundService`.
- Replace `TodoMcpTools` with Milestone 1 `LenserMcpTools` (`list_applications`, `get_application_health`, `search_logs`, `search_inbound_requests`, `get_trace_waterfall`).
- Build responsive Angular 22 Material 3 UI (`Overview`, `Explorer`, `Traces`, `Trace Waterfall`, `Applications`, `Settings`) with `360px` mobile bottom navigation and zero horizontal overflow.

---

## 2. Step-by-Step Execution Checklist

- [ ] **Task 1: Remove Todo Slice & Implement Backend Core + Data + EF Migration + Unit Tests**
  - Remove starter `Todo` files and `AppDbContext`/`DataServiceCollectionExtensions` references.
  - Implement `Core/Observability/*`, `Core/Applications/*`, `Core/Ingestion/*`, `Core/Telemetry/*`, `Core/Retention/*`, and ingestion exceptions in `Core/Exceptions/DomainExceptions.cs`.
  - Implement Entities, EF Fluent Configurations (with `DeleteBehavior.NoAction` on `HostNode` links to avoid SQL Server multiple cascade paths), `AppDbContext`, and `Data/Services/*`.
  - Register services in `Data/DataServiceCollectionExtensions.cs`.
  - Generate, apply, and format EF migration:
    ```powershell
    .\scripts\ensure-local-infra.ps1
    dotnet ef migrations add Milestone1CoreObservability --project Data/App.Data.csproj
    dotnet ef database update --project Data/App.Data.csproj
    dotnet csharpier format Data/Migrations
    ```
  - Write & run unit tests in `Tests/Core.UnitTests` (`TelemetryRedactorTests`, `ThreatTagClassifierTests`, `IngestionAndRetentionServiceTests`).

- [ ] **Task 2: API Controllers, Self-Monitoring, MCP Tools & Integration Tests**
  - Implement `API/Http/DomainExceptionHandler.cs`, `ApplicationsController`, `IngestController`, `TelemetryController`, `RetentionController`.
  - Implement `SelfMonitorTelemetryBuffer`, `SelfMonitoringMiddleware`, `SelfMonitoringSerilogSink`, `SelfMonitorBackgroundService`, `RetentionPurgeBackgroundService`, and startup `"Lenser"` self-monitor seeding in `Program.cs`.
  - Implement `API/Mcp/LenserMcpTools.cs` and update `McpServiceCollectionExtensions.cs`.
  - Update `OpenApiIntegrationTests.cs`, `McpServerIntegrationTests.cs` and add `ApplicationsAndKeysIntegrationTests.cs`, `IngestionAndTracesIntegrationTests.cs`, `RetentionIntegrationTests.cs`.
  - Run `dotnet test --project Tests/API.IntegrationTests/App.API.IntegrationTests.csproj` until 100% green.

- [ ] **Task 3: Angular Client & Unit Tests**
  - Update `ngsw-config.json` and `app.routes.ts`.
  - Implement `observability.models.ts` and `@Service()` classes (`ObservabilityContextService`, `ApplicationService`, `TelemetryService`, `RetentionService`).
  - Update `AppShellComponent` with Milestone 1 navigation, global app/time-range bar, and `360px` mobile bottom nav.
  - Implement dedicated per-component folders (`dashboard`, `applications-page`, `application-dialog`, `ingestion-key-dialog`, `explorer-page`, `request-detail-dialog`, `traces-page`, `trace-waterfall-page`, `settings-page`).
  - Write/update `.spec.ts` unit tests and run `npm run lint`, `npm test -- --watch=false`, and `npm run build:production`.

- [ ] **Task 4: Playwright E2E Verification, Formatting & Local Main Merge**
  - Update `ClientSmokeTests.cs`, `NavigationAndThemeE2ETests.cs`, `AuthSessionResilienceE2ETests.cs`, `PwaE2ETests.cs`, `McpAndPatE2ETests.cs`, and add `Milestone1ObservabilityE2ETests.cs`.
  - Rebuild solution and run `dotnet test --project Tests/Client.E2ETests/App.Client.E2ETests.csproj`.
  - Format backend (`dotnet csharpier format .`) and frontend (`npm run format` & `npm run lint:fix`).
  - Run complete solution sweep (`dotnet test App.slnx`), mark status `[x] Completed`, commit onto `feature/phase-01-core-collector-traces-and-retention`, and merge `--no-ff` into local `main`.
