# Domain Rules (`Lenser`)

> **Source of Truth:** Derived from [`docs/prd.md`](../../docs/prd.md). Always enforce these domain invariants across `Core/`, `Data/`, `Infrastructure/`, `API/`, `Client/`, and `Packages/`.

## 1. Tenancy & Access Model

- **`User` (`IAuditable`):**
  - Stores local credentials (`Email`, `NormalizedEmail`, `Username`, `NormalizedUsername`, `PasswordHash`), `IsAdmin` privilege flag (granted automatically to the first registered user), and optional external OIDC identity (`ExternalProvider`, `ExternalSubjectId`).
  - Persists user-level UI preferences in `ThemeSettings` (JSON up to 4000 chars) via `AccountController` (`/api/account/theme`).
- **`UserInvite` (`IAuditable`):**
  - Stores single-use, expiring, SHA-256 hashed invitation tokens (`inv_...` prefix, `TokenPrefix`, `TokenHash`, optional `Email`/`NormalizedEmail`, `ExpiresAt`, `RedeemedAt`, `RedeemedByUserId`, `RevokedAt`) created by Admin users via `/api/account/invites`.
  - Controls account onboarding when `Authentication:Registration:Mode` is `FirstUserOnly` (Production default) or `InviteOnly`.
- **`PersonalAccessToken` (`IAuditable`):**
  - Stores SHA-256 hashed API/MCP tokens (`pat_...` prefix, `TokenPrefix`, `TokenHash`, `ExpiresAt`, `RevokedAt`, `LastUsedAt`) scoped to `UserId`.
  - Authenticated by `PersonalAccessTokenAuthenticationHandler` for `/api/mcp` Streamable HTTP MCP endpoints.
- **Single-Tenant Self-Hosted Instance:** Every authenticated user on a Lenser server has read access to all monitored `Application`s, `HostNode`s, telemetry events, `ExceptionIssue`s, `AlarmRule`s, and `AlarmIncident`s, while instance-level configuration (`Application` CRUD/keys, `Retention` settings/purge, `NotificationChannel`s, `AlarmRule` CRUD, `Host` deletes) requires an `IsAdmin` user.
- **No Workspace/Tenant Isolation:** Do not add multi-tenant workspace partitioning that isolates monitored applications into separate customer tenants; preserve `IAuditable` (`CreatedBy`/`ModifiedBy`) for attribution on settings, keys, rules, and issue triage updates.

## 2. Monorepo & Template Sync Discipline

- Keep root `FullStackTemplate` `App.*` directories, `.csproj` names, `App.slnx`, and `App.*` C# namespaces intact so `scripts/merge-template.ps1` continues merging cleanly from `template/main`.
- Place all publishable SDKs and host agents under `Packages/`:
  - `Packages/dotnet/Lenser.Protocol` (`TylerSmart.Lenser.Protocol`)
  - `Packages/dotnet/Lenser.AspNetCore` (`TylerSmart.Lenser.AspNetCore`)
  - `Packages/dotnet/Lenser.Agent` (`TylerSmart.Lenser.Agent`)
  - `Packages/angular/lenser-angular` (`@tylersmart/lenser-angular`)

## 3. Strict Passive Security Invariant

- Threat classification (`ThreatTags` on `InboundRequestEvent`) and security `AlarmRule`s (exploit/scanner probes, SQLi/XSS/traversal, `401`/`403` brute-force bursts) are **100% passive**.
- `Lenser.AspNetCore` middleware **MUST NEVER** block, drop, rate-limit, or alter host application HTTP responses.

## 4. Zero-Impact SDK & Anti-Recursion Invariants

- **Unconfigured Safe No-Op:** Calling `builder.AddLenser()` without `Lenser:Endpoint` and `Lenser:IngestionKey` configured must be a safe, zero-overhead no-op so host apps and test suites never fail.
- **Non-Blocking Bounded Queues:** All SDK telemetry shipping uses bounded `Channel<T>` queues (drop-oldest when full) and background batching; export failures or unreachable Lenser servers must never throw into host requests.
- **Self-Monitoring Anti-Recursion:** Lenser's built-in self-monitoring (`Application.IsSystemSelfMonitor = true`) must exclude `/api/ingest/*`, `/api/_lenser/*`, `/api/hubs/*`, and outbound `NotificationDispatcher` HTTP calls to prevent infinite telemetry feedback loops.
- **Log Deduplication:** `Lenser.AspNetCore` must detect when its `Serilog` sink is active and suppress duplicate emission from its `ILoggerProvider`.

## 5. Privacy & Payload Safety Defaults

- Always redact sensitive headers (`Authorization`, `Cookie`, `Set-Cookie`, `X-Api-Key`, `Proxy-Authorization`) and secret JSON keys (`password`, `secret`, `token`, `apiKey`, `clientSecret`, `refreshToken`) before storage or transmission.
- Default body capture rules: capture text/JSON/form request bodies up to `32 KB` (skipping binary/multipart/streaming payloads), and capture response bodies only on `>= 400` status codes unless explicitly overridden in SDK options.

## 6. SQL Server Performance & Retention Discipline

- Write incoming telemetry via batched ingestion in `POST /api/ingest` rather than per-event `SaveChangesAsync` round-trips.
- Query dashboard time-series charts from `1m`/`1h` `MetricRollup` tables rather than scanning raw `MetricSample` or `InboundRequestEvent` rows.
- Execute TTL retention purges (`14d` logs/spans, `30d` requests/occurrences, `90d` issues/incidents/rollups defaults) in chunked `DELETE TOP (N)` batches to prevent SQL Server transaction log pressure.

## 7. Notification Channel Parity (`WhereHouse`)

- `NotificationChannel` and `INotificationDispatcher` must support `Ntfy`, `SlackWebhook`, `Pushover`, `SmtpEmail`, and `DiscordWebhook` with `Test Notification`, severity filtering, scheduled digests, and deterministic `mock://` / `.example` / `.invalid` endpoint simulation for integration and Playwright E2E tests.
- PWA Web Push (`IPushNotificationService`, RFC 8291/8292 VAPID) broadcasts triggered alarm incidents (`/alarms?incidentId={id}`) and scheduled health digests (`/alarms`) to enabled subscribed user devices non-fatally.
