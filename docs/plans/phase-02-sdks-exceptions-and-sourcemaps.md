# Phase 02: Zero-Touch .NET & Angular SDKs, Issue Grouping & Source Maps

> **Branch:** `feature/phase-02-sdks-exceptions-and-sourcemaps`
> **Status:** `[~]` In Progress (`[ ]` Not Started | `[~]` In Progress | `[x]` Completed)
> **PRD Reference:** `docs/prd.md` — Sections 2, 3, 4.1, 4.2, 4.6, 5, 6 (Milestone 2)

---

## 1. Scope & Objectives
- Build `Packages/dotnet/Lenser.Protocol` (`TylerSmart.Lenser.Protocol`) and `Packages/dotnet/Lenser.AspNetCore` (`TylerSmart.Lenser.AspNetCore`) with zero-touch `builder.AddLenser()`, safe unconfigured no-op, `Serilog` + `ILoggerProvider` deduplication, `DiagnosticListener` `HttpClient` + EF Core SQL spans, header/body redaction, `/api/_lenser/ingest` hybrid browser relay, and bounded `Channel<T>` batch shipping.
- Build `Packages/angular/lenser-angular` (`@tylersmart/lenser-angular`) with `provideLenser()`, `lenserInterceptor`, `LenserErrorHandler`, 25-item breadcrumb ring buffer, Core Web Vitals, console wrapping, and `sendBeacon`/`keepalive` flush.
- Implement Sentry-style `ExceptionIssue` & `ExceptionOccurrence` fingerprinting, auto-regression reopening across versions, `POST /api/sourcemaps` VLQ unminification, and dogfood both SDKs inside `API/` and `Client/`.
- Add `scripts/pack-local-sdks.ps1` and `.github/workflows/packages-publish.yml`.
- Build Angular Issues Inbox (`/issues`), Issue Detail & Unminified Stack Trace Viewer (`/issues/:id`), and Source Maps dialog.

---

## 2. Step-by-Step Execution Checklist

- [ ] **Task 1: `.NET` SDK Packages (`Lenser.Protocol` & `Lenser.AspNetCore`)**
- [ ] **Task 2: Angular SDK Package (`@tylersmart/lenser-angular`) + `ng-packagr`**
- [ ] **Task 3: Backend Issues, Source Maps, EF Migration, Dogfooding & MCP Tools**
- [ ] **Task 4: Angular Issues UI, Pack Scripts, Unit/Integration/Playwright E2E Tests & Local Main Merge**
