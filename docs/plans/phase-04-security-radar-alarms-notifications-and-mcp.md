# Phase 04: Passive Security Radar, Default Alarms, Notification Engine & Complete MCP

> **Branch:** `feature/phase-04-security-radar-alarms-notifications-and-mcp`
> **Status:** `[~]` In Progress (`[ ]` Not Started | `[~]` In Progress | `[x]` Completed)
> **PRD Reference:** `docs/prd.md` — Sections 2, 3, 4.4, 4.5, 4.6, 5, 6 (Milestone 4)

---

## 1. Scope & Objectives
- Implement passive Security Threat Radar aggregation (`ISecurityRadarService`, `GET /api/security/radar`) strictly honoring the **100% passive security invariant**.
- Seed the toggleable & tunable 7-rule Default Alarm Pack (`AlarmRule`, `AlarmIncident`), deduplication/cooldown evaluation worker (`IAlarmService`, `AlarmEvaluationBackgroundService`), immediate new/regressed exception alarming, and SignalR live alarm broadcasts.
- Implement `WhereHouse`-compatible `NotificationChannel`, `NotificationDeliveryLog`, `INotificationChannelService`, and `INotificationDispatcher` (`Ntfy`, `SlackWebhook`, `Pushover`, `SmtpEmail`, `Test Notification`, Scheduled Digests, deterministic `mock://` / `.example` / `.invalid` simulation, and `LenserSuppressionScope` anti-recursion).
- Complete all 10 PRD MCP tools by adding `list_alarm_incidents` in `LenserMcpTools`.
- Build Angular Security Radar (`/security`), Alarms & Notifications console (`/alarms`), and live SignalR alert banner in `AppShellComponent`, and pass full unit, integration, Angular Vitest, and Playwright E2E tests (`360px` mobile verified).

---

## 2. Step-by-Step Execution Checklist

- [ ] **Task 1: Domain Contracts (`App.Core`) & Outbound Notification Dispatcher (`App.Infrastructure`)**
- [ ] **Task 2: SQL Server Entities, Migration (`Milestone4AlarmsAndNotifications`) & Data Services (`App.Data`)**
- [ ] **Task 3: API Controllers, Background Workers, Startup Seed & 10th MCP Tool (`App.API`)**
- [ ] **Task 4: Angular Security Radar, Alarms & Notifications UI, and Live Alert Banner (`Client/`)**
- [ ] **Task 5: Full Verification, Pack SDKs, Local `main` Merge & Final PRD Audit**
