/**
 * Project-specific branding constants.
 *
 * When initializing a new project from this template (or maintaining a downstream fork),
 * keep all frontend brand names, icons, and localStorage prefixes in this file so shared
 * components and services merge cleanly without conflicts.
 */
export const APP_NAME = 'Lenser';
export const APP_STORAGE_PREFIX = 'lenser';
export const APP_BRAND_ICON = 'troubleshoot';
export const APP_BRAND_MARK_SRC: string | null = 'branding/mark-current-color.svg';
export const APP_BRAND_MARK_LIGHT_SRC: string | null = 'branding/mark-mono-black.svg';
export const APP_LOGIN_SUBTITLE =
  'Sign in to inspect logs, traces, exceptions, host metrics, and security alarms';
export const APP_REGISTER_SUBTITLE =
  'Create an account to monitor applications, traces, hosts, and security alarms';
export const APP_PWA_SUBTITLE = 'Add to your Home Screen for quick, full-screen access';
export const APP_PUSH_DESCRIPTION =
  'Receive instant push notifications on this device for triggered alarm incidents and scheduled health digests.';
export const APP_PWA_SUPPRESS_UPDATE_URL_SEGMENTS: readonly string[] = [];

export const APP_PREVIEW_HEADING = 'Lenser Observability';
export const APP_PREVIEW_CHIP = 'Healthy';
export const APP_PREVIEW_BODY =
  'Preview how your Material 3 palette and typography look across dashboards, trace waterfalls, and live logs.';
export const APP_PREVIEW_PRIMARY_ICON = 'monitoring';
export const APP_PREVIEW_PRIMARY_LABEL = 'Live Tail';
export const APP_PREVIEW_SECONDARY_ICON = 'account_tree';
export const APP_PREVIEW_SECONDARY_LABEL = 'Inspect Trace';

export const APP_FONT_SAMPLES: Readonly<
  Record<'roboto' | 'roboto-mono' | 'caveat' | 'share-tech' | 'pacifico', string>
> = {
  roboto: 'GET /api/orders 200 OK — p95 latency 18.4 ms',
  'roboto-mono': 'trace_id=4bf92f3577b34da6 · 14.2ms',
  caveat: 'Incident triage & postmortem notes',
  'share-tech': 'HOST-01 // CPU 24% // MEM 6.1 GB',
  pacifico: 'All Systems Operational',
};

export const APP_MCP_DESCRIPTION =
  'Personal access tokens allow external tools and AI agents (such as Antigravity, Claude Desktop, or Open WebUI) to securely query logs, inspect distributed traces, triage exception issues, monitor hosts, and manage alarms in Lenser via the Model Context Protocol (MCP).';
export const APP_MCP_PLACEHOLDER = 'e.g. Antigravity Diagnostics Agent';
export const APP_MCP_CAPABILITIES: readonly { readonly icon: string; readonly label: string }[] = [
  { icon: 'monitoring', label: 'Overview & Metrics' },
  { icon: 'bug_report', label: 'Exception Triage' },
  { icon: 'account_tree', label: 'Distributed Traces' },
  { icon: 'dns', label: 'Host Telemetry' },
  { icon: 'shield', label: 'Security & Alarms' },
];

export interface AppLegalScope {
  readonly scope: string;
  readonly purpose: string;
}

export interface AppLegalConfig {
  readonly appSummary: string;
  readonly features: readonly string[];
  readonly dataCollected: readonly string[];
  readonly googleApiScopes?: readonly AppLegalScope[];
  readonly thirdPartyServices: readonly string[];
  readonly repositoryUrl: string;
  readonly lastUpdated: string;
}

export const APP_LEGAL: AppLegalConfig = {
  appSummary:
    'Self-hosted application observability and telemetry platform for .NET and Angular, providing structured log search, W3C distributed trace waterfalls, exception issue triage, host/GPU monitoring, security radar, and alerting.',
  features: [
    'Collect and query structured application logs, exception groups, and OpenTelemetry / W3C trace waterfalls',
    'Monitor host CPU, memory, disk, network, and GPU telemetry alongside real-time live log tails',
    'Detect anomalies with security radar rules and trigger configurable alert notifications',
    'Query telemetry and manage alarm workflows securely via personal access tokens and MCP integration',
  ],
  dataCollected: [
    'Account identity information (username, email address, and external sign-in provider identifier)',
    'Application telemetry ingested by your connected services, including logs, traces, exception payloads, and host metrics',
    'Alert rule definitions, UI preferences, Web Push subscriptions, and scoped API/MCP tokens',
  ],
  thirdPartyServices: [
    'Optional OIDC/OAuth identity providers configured by your instance administrator (such as Google or Microsoft)',
    'Optional webhook or notification endpoints configured for alarm delivery',
    'Google Fonts stylesheets loaded by the web client unless customized or disabled by your deployment',
  ],
  repositoryUrl: 'https://github.com/TylerSmart/Lenser',
  lastUpdated: 'December 23, 2026',
};
