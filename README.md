<p align="center">
  <img src="docs/branding/social-banner-1280x640.svg" alt="Lenser — Self-hosted Application Insights, distributed tracing &amp; security radar" width="100%" />
</p>

# Lenser (.NET 10 + Angular 22)

[![License: MIT](https://img.shields.io/badge/License-MIT-yellow.svg)](LICENSE)
[![Publish Docker](https://github.com/TylerSmart/Lenser/actions/workflows/docker-publish.yml/badge.svg)](https://github.com/TylerSmart/Lenser/actions/workflows/docker-publish.yml)

**Lenser** is a self-hosted **Application Insights & Sentry-style observability platform** built with **ASP.NET Core 10**, **Entity Framework Core 10 (SQL Server)**, and **Angular 22 (Material 3)**, paired with zero-touch telemetry SDKs for **.NET** (`TylerSmart.Lenser.AspNetCore`), **Angular** (`@tylersmart/lenser-angular`), and a standalone **Host/GPU Metrics Agent** (`Lenser.Agent`).

See the **[Product Requirements Document (PRD)](docs/prd.md)** for the full architecture, domain model, SDK design, security radar, and 4-milestone roadmap.

---

## Core Capabilities

- **Zero-Refactor `.NET` & `Angular` Instrumentation**:
  - Install `TylerSmart.Lenser.AspNetCore` and call `builder.AddLenser();` once—automatically captures structured logs (`Serilog` sink + `ILoggerProvider`), unhandled exceptions, inbound HTTP requests (IP, route, redacted headers & smart safe bodies), outbound `HttpClient` calls, and EF Core SQL query timings.
  - Install `@tylersmart/lenser-angular` and add `provideLenser()` + `lenserInterceptor`—captures unhandled browser/Angular errors, console warnings/errors, router navigations, Core Web Vitals, breadcrumbs, and propagates W3C `traceparent` headers.
  - **Hybrid Ingestion Relay**: Paired Angular SPAs automatically relay through `/api/_lenser/ingest` on their own `.NET` API (zero CORS, ad-blocker proof, single connection string), with direct-to-Lenser mode also supported for standalone SPAs.
- **Full End-to-End W3C Trace Waterfall & Sentry-Style Issue Triage**:
  - Correlate browser HTTP calls $\rightarrow$ `.NET` inbound requests $\rightarrow$ logs, exceptions, outbound HTTP spans, and SQL queries under one W3C `TraceId`.
  - Fingerprint and deduplicate exceptions into `Open` / `Resolved` / `Ignored` issues with automatic regression detection and Angular Source Map (`.js.map`) unminification.
- **Process, Container, Host & GPU Performance (`Lenser.AspNetCore` + `Lenser.Agent`)**:
  - Track CPU, RAM, .NET GC/ThreadPool, Disk, and GPU utilization/VRAM/temperature/power inside instrumented `.NET` APIs and on non-.NET hosts (dedicated GPU/Ollama servers, TrueNAS hosts).
- **Passive Security Radar, Default Alarms & Embedded MCP Server (`/api/mcp`)**:
  - Pre-seeded default alarm rules for exploit/scanner probes (`.env`, `wp-admin`, traversal, SQLi/XSS), `401`/`403` brute-force bursts, `5xx` spikes, new/regressed exceptions, high P95 latency, resource saturation, and missing heartbeats (**strictly passive observation & alerting—never blocks app traffic**).
  - Outbound notifications via **ntfy**, **Slack Webhooks**, **Pushover**, and **SMTP Email**, plus SignalR **Live Tail** and an embedded `/api/mcp` server for AI debugging workflows.

---

## Monorepo Layout

| Path                                     | Responsibility                                                                                                                                                                    |
| :--------------------------------------- | :-------------------------------------------------------------------------------------------------------------------------------------------------------------------------------- |
| [`docs/prd.md`](docs/prd.md)             | **Source of Truth** for product requirements, domain model, and phased roadmap.                                                                                                   |
| `Core/` (`App.Core`)                     | Domain interfaces, immutable `record` DTOs/Requests, and `DomainExceptions`.                                                                                                      |
| `Data/` (`App.Data`)                     | `AppDbContext`, EF entities (`Entities/`), fluent configs (`Configurations/`), migrations, and data services.                                                                     |
| `Infrastructure/` (`App.Infrastructure`) | Auth tokens, OIDC, notification dispatchers, host/GPU metrics, and external integrations.                                                                                         |
| `API/` (`App.API`)                       | Thin HTTP controllers, SignalR hubs, `/api/mcp` server, and SPA static hosting.                                                                                                   |
| `Client/` (`App.Client`)                 | Angular 22 Material 3 dashboard SPA (`src/app/app.branding.ts`, `core/`, `features/`).                                                                                            |
| `Packages/`                              | Publishable client SDKs & host agent (`Packages/dotnet/Lenser.Protocol`, `Packages/dotnet/Lenser.AspNetCore`, `Packages/dotnet/Lenser.Agent`, `Packages/angular/lenser-angular`). |
| `Tests/`                                 | `Tests/Core.UnitTests`, `Tests/Infrastructure.UnitTests`, `Tests/API.IntegrationTests`, `Tests/Client.E2ETests`.                                                                  |

---

## Published SDKs & Agent Packages (`1.0.0`)

Tagging a `v*.*.*` release (see the **[Versioning & Release Guide](docs/releasing.md)**) publishes both the Lenser server container (`ghcr.io/tylersmart/lenser`) and all companion SDK/agent packages to GitHub Packages / GHCR:

- **NuGet (`.NET 10`)**: `TylerSmart.Lenser.Protocol`, `TylerSmart.Lenser.AspNetCore`, `TylerSmart.Lenser.Agent` (`https://nuget.pkg.github.com/tylersmart/index.json`)
- **npm (`Angular 22+`)**: `@tylersmart/lenser-angular` (`https://npm.pkg.github.com`)
- **Container Image (`Host/GPU Agent`)**: `ghcr.io/tylersmart/lenser-agent:latest` (plus `1.0.0`, `1.0`, `1` on stable releases)

---

## Quick Start (Docker)

Launch the full Lenser server and SQL Server database using Docker Compose:

```yaml
name: lenser-prod

services:
  api:
    image: ghcr.io/tylersmart/lenser:latest
    container_name: lenser-api
    restart: unless-stopped
    ports:
      # Randomized host port (58417 -> 8080) to avoid port collisions across multiple apps on your NAS/server.
      - "58417:8080"
    environment:
      ASPNETCORE_ENVIRONMENT: Production
      ASPNETCORE_HTTP_PORTS: 8080
      ConnectionStrings__DefaultConnection: "Server=sqlserver;Database=Lenser;User Id=sa;Password=YourStrongPassword123!_MustIncludeCaps;TrustServerCertificate=True;"
      Authentication__Jwt__Secret: "ReplaceWithAStrongSecretKeyAtLeast32CharactersLong!"
    depends_on:
      sqlserver:
        condition: service_healthy

  sqlserver:
    image: mcr.microsoft.com/mssql/server:2022-latest
    container_name: lenser-sqlserver
    restart: unless-stopped
    environment:
      ACCEPT_EULA: "Y"
      MSSQL_SA_PASSWORD: "YourStrongPassword123!_MustIncludeCaps"
      MSSQL_PID: "Developer"
    volumes:
      - sqlserver_data:/var/opt/mssql
    healthcheck:
      test:
        [
          "CMD-SHELL",
          "/opt/mssql-tools18/bin/sqlcmd -S localhost -U sa -P 'YourStrongPassword123!_MustIncludeCaps' -C -Q 'SELECT 1' -b -o /dev/null",
        ]
      interval: 5s
      timeout: 5s
      retries: 24
      start_period: 20s

volumes:
  sqlserver_data:
```

Run `docker compose up -d` and open `http://localhost:58417` in your web browser.

---

## Documentation

- 📘 **[Product Requirements Document (PRD)](docs/prd.md)** — Full Lenser architecture, SDK specifications, alarm rules, and roadmap.
- 🐳 **[Production Docker Deployment Guide](docs/deployment/docker-deployment.md)** — Step-by-step production deployment with reverse proxies, backups, and environment configuration.
- 🚀 **[TrueNAS Scale Deployment Guide](docs/deployment/truenas-scale.md)** — Native Docker Compose setup for TrueNAS Scale and ZFS datasets.
- 🔐 **[OIDC & SSO Authentication Guide](docs/deployment/oidc-authentication.md)** — Configure Single Sign-On with Google OAuth 2.0, Authentik, Keycloak, or Microsoft Entra ID.
- 🎭 **[Playwright E2E Testing & Debugging Guide](docs/e2e-testing-and-debugging.md)** — Running, visually debugging, and inspecting failure artifacts for Playwright tests.
- 🛠️ **[Contributing & Development Guide](docs/contributing.md)** — Workstation setup, EF Core migrations, code formatting, and test execution.
- 🏷️ **[Versioning & Release Guide](docs/releasing.md)** — Cutting versioned `v*.*.*` releases via Git tags or GitHub Releases to publish GHCR images and SDK packages.
- 🔄 **[Upstream Template Sync Guide](docs/template-sync.md)** — How to merge upstream `FullStackTemplate` updates cleanly using `scripts/merge-template.ps1`.
- 🎨 **[Brand Assets & Monochrome Guidelines](docs/branding/README.md)** — VectorCraft master brand suite, monochrome SVG/PNG assets, and Material 3 adaptive tokens.

---

## License

This project is free and open-source software licensed under the **[MIT License](LICENSE)**.
