export type ApplicationEnvironment = 'Production' | 'Staging' | 'Development' | 0 | 1 | 2;
export type ApplicationHealthStatus =
  'Healthy' | 'Warning' | 'Critical' | 'Offline' | 0 | 1 | 2 | 3;
export type IngestionKeyType = 'BackendOrRelay' | 'PublicBrowser' | 0 | 1;
export type TelemetrySourceRole = 'DotNetApi' | 'AngularClient' | 'HostAgent' | 0 | 1 | 2;
export type TelemetryLogLevel =
  'Trace' | 'Debug' | 'Information' | 'Warning' | 'Error' | 'Critical' | 0 | 1 | 2 | 3 | 4 | 5;
export type TimeRangePreset = '15m' | '1h' | '6h' | '24h' | '7d' | '30d' | '90d' | 'custom';
export type TimeGranularityPreset = 'auto' | '1m' | '5m' | '15m' | '1h' | '6h' | '1d';

export interface ApplicationHealthSignalDto {
  readonly code: string;
  readonly severity: 'warning' | 'critical' | 'offline' | string;
  readonly label: string;
  readonly detail: string;
  readonly actionRoute: string;
  readonly actionQueryParams?: Readonly<Record<string, string>> | null;
}

export interface ApplicationDto {
  readonly id: string;
  readonly name: string;
  readonly slug: string;
  readonly environment: number | string;
  readonly description: string | null;
  readonly isSystemSelfMonitor: boolean;
  readonly logRetentionDays: number | null;
  readonly requestRetentionDays: number | null;
  readonly issueRetentionDays: number | null;
  readonly lastSeenAt: string | null;
  readonly healthStatus: number | string;
  readonly activeKeyCount: number;
  readonly requestCount24h: number;
  readonly errorCount24h: number;
  readonly avgLatencyMs24h: number;
  readonly p95LatencyMs24h: number;
  readonly createdAt: string;
  readonly modifiedAt: string;
  readonly openIssueCount?: number;
  readonly activeIncidentCount?: number;
  readonly errorLogCount24h?: number;
  readonly healthSummary?: string | null;
  readonly healthSignals?: readonly ApplicationHealthSignalDto[] | null;
}

export function healthSignalIcon(code: string): string {
  switch (code) {
    case 'active_incidents':
      return 'notifications_active';
    case 'open_issues':
      return 'bug_report';
    case 'http_5xx':
      return 'error';
    case 'error_logs':
      return 'terminal';
    case 'high_latency':
      return 'schedule';
    case 'offline_hosts':
      return 'dns';
    default:
      return 'warning';
  }
}

export interface CreateApplicationRequest {
  readonly name: string;
  readonly environment: number;
  readonly description?: string | null;
  readonly logRetentionDays?: number | null;
  readonly requestRetentionDays?: number | null;
  readonly issueRetentionDays?: number | null;
}

export type UpdateApplicationRequest = CreateApplicationRequest;

export interface IngestionKeyDto {
  readonly id: string;
  readonly applicationId: string;
  readonly name: string;
  readonly keyType: number | string;
  readonly keyPrefix: string;
  readonly allowedOrigins: string | null;
  readonly rateLimitRps: number;
  readonly revokedAt: string | null;
  readonly lastUsedAt: string | null;
  readonly createdAt: string;
}

export interface CreatedIngestionKeyDto {
  readonly key: IngestionKeyDto;
  readonly plaintextKey: string;
}

export interface CreateIngestionKeyRequest {
  readonly name: string;
  readonly keyType: number;
  readonly allowedOrigins?: string | null;
  readonly rateLimitRps: number;
}

export interface TestTelemetryResultDto {
  readonly applicationId: string;
  readonly traceId: string;
  readonly acceptedRequests: number;
  readonly acceptedSpans: number;
  readonly acceptedLogs: number;
}

export interface InboundRequestSummaryDto {
  readonly id: string;
  readonly traceId: string;
  readonly spanId: string;
  readonly applicationId: string;
  readonly applicationName: string;
  readonly timestamp: string;
  readonly method: string;
  readonly routeTemplate: string | null;
  readonly path: string;
  readonly queryString: string | null;
  readonly statusCode: number;
  readonly durationMs: number;
  readonly clientIp: string | null;
  readonly threatTags: number;
  readonly threatTagNames: readonly string[];
}

export interface InboundRequestDetailDto {
  readonly id: string;
  readonly traceId: string;
  readonly spanId: string;
  readonly parentSpanId: string | null;
  readonly applicationId: string;
  readonly applicationName: string;
  readonly hostNodeId: string | null;
  readonly hostName: string | null;
  readonly timestamp: string;
  readonly method: string;
  readonly routeTemplate: string | null;
  readonly path: string;
  readonly queryString: string | null;
  readonly statusCode: number;
  readonly durationMs: number;
  readonly clientIp: string | null;
  readonly userAgent: string | null;
  readonly authenticatedUserId: string | null;
  readonly requestHeadersJson: string | null;
  readonly responseHeadersJson: string | null;
  readonly requestBody: string | null;
  readonly responseBody: string | null;
  readonly requestSizeBytes: number | null;
  readonly responseSizeBytes: number | null;
  readonly isBodyTruncated: boolean;
  readonly threatTags: number;
  readonly threatTagNames: readonly string[];
  readonly appVersion: string | null;
}

export interface LogEntryDto {
  readonly id: string;
  readonly applicationId: string;
  readonly applicationName: string;
  readonly sourceRole: number | string;
  readonly level: number | string;
  readonly category: string;
  readonly message: string;
  readonly messageTemplate: string | null;
  readonly propertiesJson: string | null;
  readonly traceId: string | null;
  readonly spanId: string | null;
  readonly appVersion: string | null;
  readonly timestamp: string;
}

export interface ObservabilityOverviewDto {
  readonly totalApplications: number;
  readonly healthyApplications: number;
  readonly onlineHostNodes: number;
  readonly totalRequests: number;
  readonly clientErrorRequests: number;
  readonly serverErrorRequests: number;
  readonly errorRatePercent: number;
  readonly avgLatencyMs: number;
  readonly p95LatencyMs: number;
  readonly threatTaggedRequests: number;
  readonly warningAndErrorLogs: number;
  readonly applications: readonly ApplicationDto[];
  readonly recentRequests: readonly InboundRequestSummaryDto[];
  readonly recentLogs: readonly LogEntryDto[];
}

export interface TraceSummaryDto {
  readonly traceId: string;
  readonly applicationId: string;
  readonly applicationName: string;
  readonly rootOperation: string;
  readonly method: string | null;
  readonly statusCode: number | null;
  readonly totalDurationMs: number;
  readonly spanCount: number;
  readonly sqlSpanCount: number;
  readonly httpSpanCount: number;
  readonly logCount: number;
  readonly hasErrors: boolean;
  readonly startedAt: string;
  readonly duplicateSqlSpanCount?: number;
  readonly hasNPlusOneSuspect?: boolean;
}

export interface TraceExceptionSummaryDto {
  readonly occurrenceId: string;
  readonly issueId: string;
  readonly exceptionType: string;
  readonly message: string;
  readonly spanId: string | null;
  readonly culprit: string | null;
  readonly timestamp: string;
}

export interface TraceNPlusOneSuspectDto {
  readonly normalizedSql: string;
  readonly executionCount: number;
  readonly totalDurationMs: number;
  readonly spanIds: readonly string[];
}

export interface TraceWaterfallNodeDto {
  readonly spanId: string;
  readonly parentSpanId: string | null;
  readonly depth: number;
  readonly kind: string;
  readonly applicationId: string;
  readonly applicationName: string;
  readonly operationName: string;
  readonly target: string | null;
  readonly method: string | null;
  readonly statusCode: number | null;
  readonly success: boolean;
  readonly timestamp: string;
  readonly startOffsetMs: number;
  readonly durationMs: number;
  readonly metadataJson: string | null;
  readonly inboundRequestId: string | null;
}

export interface TraceWaterfallDto {
  readonly traceId: string;
  readonly startedAt: string;
  readonly totalDurationMs: number;
  readonly spanCount: number;
  readonly errorCount: number;
  readonly nodes: readonly TraceWaterfallNodeDto[];
  readonly logs: readonly LogEntryDto[];
  readonly exceptions?: readonly TraceExceptionSummaryDto[] | null;
  readonly nPlusOneSuspects?: readonly TraceNPlusOneSuspectDto[] | null;
}

export interface EndpointPerformanceDto {
  readonly applicationId: string;
  readonly applicationName: string;
  readonly method: string;
  readonly endpoint: string;
  readonly requestCount: number;
  readonly error4xxCount: number;
  readonly error5xxCount: number;
  readonly errorRatePercent: number;
  readonly avgDurationMs: number;
  readonly p50DurationMs: number;
  readonly p95DurationMs: number;
  readonly totalDurationMs: number;
  readonly avgSqlSpansPerReq: number;
}

export interface ApplicationReleaseDto {
  readonly id: string;
  readonly applicationId: string;
  readonly applicationName: string;
  readonly appVersion: string;
  readonly firstSeenAt: string;
  readonly lastSeenAt: string;
  readonly notes: string | null;
}

export interface RetentionSettingsDto {
  readonly logRetentionDays: number;
  readonly requestRetentionDays: number;
  readonly issueRetentionDays: number;
  readonly lastPurgeAt: string | null;
  readonly lastPurgeDeletedRows: number;
}

export interface UpdateRetentionSettingsRequest {
  readonly logRetentionDays: number;
  readonly requestRetentionDays: number;
  readonly issueRetentionDays: number;
}

export interface TableStorageStatDto {
  readonly tableName: string;
  readonly category: string;
  readonly totalRows: number;
  readonly expiredRows: number;
  readonly retentionPolicySummary: string;
  readonly estimatedSizeBytes?: number | null;
}

export interface ApplicationRetentionOverrideDto {
  readonly applicationId: string;
  readonly applicationName: string;
  readonly logRetentionDays: number | null;
  readonly requestRetentionDays: number | null;
  readonly issueRetentionDays: number | null;
}

export interface StorageInspectionDto {
  readonly globalSettings: RetentionSettingsDto;
  readonly totalTelemetryRows: number;
  readonly totalExpiredRows: number;
  readonly tables: readonly TableStorageStatDto[];
  readonly applicationOverrides: readonly ApplicationRetentionOverrideDto[];
  readonly totalDatabaseSizeBytes?: number | null;
  readonly sourceMapDiskBytes?: number;
  readonly sourceMapArtifactCount?: number;
  readonly expiredSourceMapCount?: number;
}

export interface RetentionPurgeResultDto {
  readonly deletedLogs: number;
  readonly deletedSpans: number;
  readonly deletedRequests: number;
  readonly totalDeleted: number;
  readonly purgedAt: string;
  readonly hasMoreExpired?: boolean;
}

export function formatEnvironmentLabel(value: number | string): string {
  switch (value) {
    case 0:
    case 'Production':
      return 'Production';
    case 1:
    case 'Staging':
      return 'Staging';
    case 2:
    case 'Development':
      return 'Development';
    default:
      return String(value);
  }
}

export function formatHealthLabel(value: number | string): string {
  switch (value) {
    case 0:
    case 'Healthy':
      return 'Healthy';
    case 1:
    case 'Warning':
      return 'Warning';
    case 2:
    case 'Critical':
      return 'Critical';
    case 3:
    case 'Offline':
      return 'Offline';
    default:
      return String(value);
  }
}

export function formatLogLevelLabel(value: number | string): string {
  switch (value) {
    case 0:
    case 'Trace':
      return 'Trace';
    case 1:
    case 'Debug':
      return 'Debug';
    case 2:
    case 'Information':
      return 'Information';
    case 3:
    case 'Warning':
      return 'Warning';
    case 4:
    case 'Error':
      return 'Error';
    case 5:
    case 'Critical':
      return 'Critical';
    default:
      return String(value);
  }
}

export function formatAppVersion(version: string | null | undefined): string {
  const trimmed = version?.trim() ?? '';
  if (!trimmed) {
    return '';
  }
  if (/^[vV]+\d/.test(trimmed)) {
    return `v${trimmed.replace(/^[vV]+/, '')}`;
  }
  if (/^\d+\.\d/.test(trimmed)) {
    return `v${trimmed}`;
  }
  return trimmed;
}

export function formatCompactAppVersion(version: string | null | undefined): string {
  const formatted = formatAppVersion(version);
  if (!formatted) {
    return '';
  }
  const withoutBuild = formatted.includes('+')
    ? formatted.slice(0, formatted.indexOf('+'))
    : formatted;
  if (/^[0-9a-f]{8,40}$/i.test(withoutBuild)) {
    return withoutBuild.slice(0, 7);
  }
  return withoutBuild;
}

export type ExceptionIssueStatus = 'Open' | 'Resolved' | 'Ignored' | 0 | 1 | 2;

export interface ResolvedStackFrameDto {
  readonly rawFrame: string;
  readonly functionName: string | null;
  readonly filePath: string | null;
  readonly lineNumber: number | null;
  readonly columnNumber: number | null;
  readonly isResolved: boolean;
  readonly isInApp: boolean;
  readonly preContext: readonly string[] | null;
  readonly contextLine: string | null;
  readonly postContext: readonly string[] | null;
}

export interface SourceMapArtifactDto {
  readonly id: string;
  readonly applicationId: string;
  readonly applicationName: string;
  readonly appVersion: string;
  readonly minifiedFilePath: string;
  readonly sha256Hash: string;
  readonly fileSizeBytes: number;
  readonly uploadedAt: string;
}

export interface UploadSourceMapRequest {
  readonly applicationId: string;
  readonly appVersion: string;
  readonly minifiedFilePath: string;
  readonly sourceMapJson: string;
}

export interface ExceptionIssueSummaryDto {
  readonly id: string;
  readonly applicationId: string;
  readonly applicationName: string;
  readonly fingerprintHash: string;
  readonly exceptionType: string;
  readonly title: string;
  readonly culprit: string | null;
  readonly sourceRole: number | string;
  readonly status: number | string;
  readonly isRegressed: boolean;
  readonly regressionCount: number;
  readonly occurrenceCount: number;
  readonly resolvedInVersion: string | null;
  readonly lastSeenVersion: string | null;
  readonly firstSeenAt: string;
  readonly lastSeenAt: string;
}

export interface ExceptionOccurrenceDto {
  readonly id: string;
  readonly exceptionIssueId: string;
  readonly traceId: string | null;
  readonly inboundRequestId: string | null;
  readonly sourceRole: number | string;
  readonly exceptionType: string;
  readonly message: string;
  readonly stackTrace: string | null;
  readonly frames: readonly ResolvedStackFrameDto[];
  readonly innerExceptionsJson: string | null;
  readonly breadcrumbsJson: string | null;
  readonly requestPath: string | null;
  readonly browserUrl: string | null;
  readonly clientIp: string | null;
  readonly userAgent: string | null;
  readonly appVersion: string | null;
  readonly timestamp: string;
}

export interface IssueOccurrenceBucketDto {
  readonly bucketStart: string;
  readonly count: number;
}

export interface ExceptionIssueDetailDto {
  readonly issue: ExceptionIssueSummaryDto;
  readonly latestOccurrence: ExceptionOccurrenceDto | null;
  readonly recentOccurrences: readonly ExceptionOccurrenceDto[];
  readonly occurrenceHistory?: readonly IssueOccurrenceBucketDto[] | null;
}

export interface BulkUpdateIssueStatusRequest {
  readonly issueIds: readonly string[];
  readonly status: number;
  readonly resolvedInVersion?: string | null;
}

export interface BulkIssueStatusResultDto {
  readonly updatedCount: number;
}

export function formatIssueStatusLabel(value: number | string): string {
  switch (value) {
    case 0:
    case 'Open':
      return 'Open';
    case 1:
    case 'Resolved':
      return 'Resolved';
    case 2:
    case 'Ignored':
      return 'Ignored';
    default:
      return String(value);
  }
}

export function formatKeyTypeLabel(value: number | string): string {
  switch (value) {
    case 0:
    case 'BackendOrRelay':
      return 'Backend / Hybrid Relay';
    case 1:
    case 'PublicBrowser':
      return 'Public Browser';
    default:
      return String(value);
  }
}

export type HostRole = 'DotNetApi' | 'HostAgent' | 0 | 1;
export type MetricRollupGranularity = 'OneMinute' | 'OneHour' | 0 | 1;
export type LiveTelemetryEventKind =
  'Log' | 'Request' | 'Exception' | 'HostMetric' | 'Alarm' | 0 | 1 | 2 | 3 | 4;

export interface GpuDeviceDto {
  readonly index: number;
  readonly name: string;
  readonly vendor: string;
  readonly utilizationPercent: number;
  readonly vramUsedMb: number;
  readonly vramTotalMb: number;
  readonly vramPercent: number;
  readonly temperatureC: number | null;
  readonly powerDrawWatts: number | null;
}

export interface HostMetricPointDto {
  readonly timestamp: string;
  readonly cpuPercent: number;
  readonly processCpuPercent: number | null;
  readonly ramUsedMb: number;
  readonly ramTotalMb: number;
  readonly ramPercent: number;
  readonly containerMemoryLimitMb: number | null;
  readonly containerCpuLimitCores: number | null;
  readonly gcHeapMb: number | null;
  readonly threadPoolQueueLength: number | null;
  readonly diskUsedPercent: number | null;
  readonly gpus: readonly GpuDeviceDto[];
}

export interface HostNodeSummaryDto {
  readonly id: string;
  readonly applicationId: string | null;
  readonly applicationName: string | null;
  readonly hostName: string;
  readonly instanceId: string;
  readonly role: number | string;
  readonly osDescription: string | null;
  readonly architecture: string | null;
  readonly cpuModel: string | null;
  readonly logicalCores: number | null;
  readonly totalMemoryMb: number | null;
  readonly sdkVersion: string | null;
  readonly lastHeartbeatAt: string | null;
  readonly isOnline: boolean;
  readonly cpuPercent: number | null;
  readonly ramPercent: number | null;
  readonly diskUsedPercent: number | null;
  readonly gpuCount: number;
  readonly maxGpuUtilizationPercent: number | null;
  readonly maxGpuVramPercent: number | null;
  readonly physicalHostName?: string | null;
  readonly processCpuPercent?: number | null;
  readonly gcHeapMb?: number | null;
  readonly containerMemoryLimitMb?: number | null;
}

export interface HostNodeDetailDto {
  readonly summary: HostNodeSummaryDto;
  readonly ramUsedMb: number | null;
  readonly containerMemoryLimitMb: number | null;
  readonly containerCpuLimitCores: number | null;
  readonly gcHeapMb: number | null;
  readonly gen0Collections: number | null;
  readonly gen1Collections: number | null;
  readonly gen2Collections: number | null;
  readonly threadPoolQueueLength: number | null;
  readonly gpus: readonly GpuDeviceDto[];
  readonly recentMetrics: readonly HostMetricPointDto[];
  readonly siblingInstances?: readonly HostNodeSummaryDto[] | null;
}

export interface AssignPhysicalHostRequest {
  readonly hostIds: readonly string[];
  readonly physicalHostName: string | null;
}

export interface AssignPhysicalHostResultDto {
  readonly updatedCount: number;
  readonly physicalHostName: string | null;
}

export function resolveEffectiveHostName(
  host: Pick<HostNodeSummaryDto, 'hostName' | 'physicalHostName'>,
): string {
  const physical = host.physicalHostName?.trim();
  if (physical) {
    return physical;
  }
  const raw = host.hostName?.trim();
  return raw || 'unknown-host';
}

export function normalizeHostGroupKey(
  host: Pick<HostNodeSummaryDto, 'hostName' | 'physicalHostName'>,
): string {
  return resolveEffectiveHostName(host).toLowerCase();
}

export interface TimeSeriesPointDto {
  readonly bucketStart: string;
  readonly requestCount: number;
  readonly http4xxCount: number;
  readonly http5xxCount: number;
  readonly avgDurationMs: number;
  readonly p50DurationMs: number;
  readonly p95DurationMs: number;
  readonly p99DurationMs: number;
  readonly avgCpuPercent: number;
  readonly avgRamPercent: number;
  readonly avgGcHeapMb: number;
  readonly avgLcpMs: number | null;
  readonly avgInpMs: number | null;
  readonly avgClsScore: number | null;
}

export interface TelemetryTimeSeriesDto {
  readonly granularity: number | string;
  readonly windowMinutes: number;
  readonly points: readonly TimeSeriesPointDto[];
  readonly bucketMinutes?: number;
}

export interface LiveDashboardRefreshSignalDto {
  readonly applicationId: string | null;
  readonly timestamp: string;
  readonly affectsBadgeCounts?: boolean;
}

export interface DashboardLiveSnapshotDto {
  readonly overview: ObservabilityOverviewDto;
  readonly timeSeries: TelemetryTimeSeriesDto;
}

export interface GlobalSearchHitDto {
  readonly kind: string;
  readonly id: string;
  readonly title: string;
  readonly subtitle: string;
  readonly route: string;
}

export interface GlobalSearchResultDto {
  readonly query: string;
  readonly hits: readonly GlobalSearchHitDto[];
}

export interface LiveHostMetricUpdateDto {
  readonly summary: HostNodeSummaryDto;
  readonly point: HostMetricPointDto;
  readonly gen0Collections: number | null;
  readonly gen1Collections: number | null;
  readonly gen2Collections: number | null;
  readonly gpus: readonly GpuDeviceDto[];
}

export interface HostPruneResultDto {
  readonly deletedCount: number;
}

export interface LiveTelemetryEventDto {
  readonly id: string;
  readonly kind: number | string;
  readonly applicationId: string | null;
  readonly applicationName: string;
  readonly timestamp: string;
  readonly severity: string;
  readonly title: string;
  readonly summary: string;
  readonly traceId: string | null;
  readonly issueId: string | null;
  readonly hostNodeId: string | null;
  readonly incidentId: string | null;
  readonly logLevel: number | string | null;
  readonly hostMetric?: LiveHostMetricUpdateDto | null;
}

export function formatHostRoleLabel(value: number | string): string {
  switch (value) {
    case 0:
    case 'DotNetApi':
      return '.NET API';
    case 1:
    case 'HostAgent':
      return 'Lenser.Agent';
    default:
      return String(value);
  }
}

export function formatLiveEventKindLabel(value: number | string): string {
  switch (value) {
    case 0:
    case 'Log':
      return 'Log';
    case 1:
    case 'Request':
      return 'Request';
    case 2:
    case 'Exception':
      return 'Exception';
    case 3:
    case 'HostMetric':
      return 'Host Metric';
    case 4:
    case 'Alarm':
      return 'Alarm';
    default:
      return String(value);
  }
}

export interface SecurityTagBreakdownDto {
  readonly tagName: string;
  readonly count: number;
}

export interface SecurityOffendingIpDto {
  readonly clientIp: string;
  readonly probeCount: number;
  readonly authFailureCount: number;
  readonly threatTags: readonly string[];
  readonly lastSeenAt: string;
  readonly samplePath: string;
  readonly sampleTraceId: string | null;
}

export interface SecurityTargetedPathDto {
  readonly path: string;
  readonly hitCount: number;
  readonly lastStatusCode: number;
  readonly threatTags: readonly string[];
}

export interface SecurityRadarOverviewDto {
  readonly windowMinutes: number;
  readonly totalThreatEvents: number;
  readonly exploitProbeEvents: number;
  readonly authFailureEvents: number;
  readonly distinctOffendingIps: number;
  readonly tagBreakdown: readonly SecurityTagBreakdownDto[];
  readonly topOffendingIps: readonly SecurityOffendingIpDto[];
  readonly targetedPaths: readonly SecurityTargetedPathDto[];
  readonly recentThreatRequests: readonly InboundRequestSummaryDto[];
}

export interface AlarmRuleDto {
  readonly id: string;
  readonly applicationId: string | null;
  readonly applicationName: string | null;
  readonly hostNodeId: string | null;
  readonly hostName: string | null;
  readonly name: string;
  readonly ruleType: number | string;
  readonly severity: number | string;
  readonly thresholdValue: number;
  readonly windowMinutes: number;
  readonly cooldownMinutes: number;
  readonly isBuiltInDefault: boolean;
  readonly isEnabled: boolean;
  readonly createdAt: string;
  readonly modifiedAt: string;
  readonly autoResolve?: boolean;
  readonly autoResolveConsecutiveHealthyChecks?: number;
  readonly minSampleCount?: number;
  readonly useMedianLatency?: boolean;
  readonly targetPathPattern?: string | null;
  readonly excludedPathPatterns?: string | null;
}

export interface SaveAlarmRuleRequest {
  readonly name: string;
  readonly ruleType: number;
  readonly severity: number;
  readonly thresholdValue: number;
  readonly windowMinutes: number;
  readonly cooldownMinutes: number;
  readonly applicationId?: string | null;
  readonly hostNodeId?: string | null;
  readonly isEnabled: boolean;
  readonly autoResolve?: boolean;
  readonly autoResolveConsecutiveHealthyChecks?: number;
  readonly minSampleCount?: number;
  readonly useMedianLatency?: boolean;
  readonly targetPathPattern?: string | null;
  readonly excludedPathPatterns?: string | null;
}

export interface ExcludeIncidentEndpointResultDto {
  readonly incident: AlarmIncidentDto;
  readonly rule: AlarmRuleDto;
  readonly excludedEndpoint: string;
}

export interface AlarmIncidentDto {
  readonly id: string;
  readonly alarmRuleId: string;
  readonly ruleName: string;
  readonly ruleType: number | string;
  readonly applicationId: string | null;
  readonly applicationName: string | null;
  readonly hostNodeId: string | null;
  readonly hostName: string | null;
  readonly deduplicationKey: string;
  readonly status: number | string;
  readonly severity: number | string;
  readonly title: string;
  readonly summary: string;
  readonly evidenceJson: string | null;
  readonly triggeredAt: string;
  readonly acknowledgedAt: string | null;
  readonly acknowledgedByUserId: string | null;
  readonly resolvedAt: string | null;
  readonly isAutoResolved?: boolean;
  readonly resolutionNote?: string | null;
}

export interface AlarmEvaluationSummaryDto {
  readonly rulesEvaluated: number;
  readonly incidentsTriggered: number;
  readonly notificationsDispatched: number;
  readonly evaluatedAt: string;
  readonly incidentsAutoResolved?: number;
}

export interface BulkIncidentActionRequest {
  readonly incidentIds?: readonly string[] | null;
  readonly statusFilter?: number | null;
  readonly applicationIds?: readonly string[] | null;
}

export interface BulkIncidentActionResultDto {
  readonly updatedCount: number;
}

export interface AlarmSilenceWindowDto {
  readonly id: string;
  readonly name: string;
  readonly applicationId: string | null;
  readonly applicationName: string | null;
  readonly hostNodeId: string | null;
  readonly hostName: string | null;
  readonly alarmRuleId: string | null;
  readonly alarmRuleName: string | null;
  readonly startsAt: string;
  readonly endsAt: string;
  readonly reason: string | null;
  readonly isActive: boolean;
  readonly createdAt: string;
}

export interface CreateAlarmSilenceWindowRequest {
  readonly name: string;
  readonly durationMinutes: number;
  readonly applicationId?: string | null;
  readonly hostNodeId?: string | null;
  readonly alarmRuleId?: string | null;
  readonly startsAt?: string | null;
  readonly reason?: string | null;
}

export type SyntheticMonitorType = 'Http' | 'Tcp' | 0 | 1;
export type SyntheticCheckStatus = 'Up' | 'Degraded' | 'Down' | 0 | 1 | 2;

export interface SyntheticCheckPointDto {
  readonly timestamp: string;
  readonly status: number | string;
  readonly statusCode: number | null;
  readonly latencyMs: number;
  readonly errorMessage: string | null;
  readonly sslExpiresAt: string | null;
  readonly sslDaysRemaining: number | null;
}

export interface SyntheticMonitorSummaryDto {
  readonly id: string;
  readonly applicationId: string | null;
  readonly applicationName: string | null;
  readonly name: string;
  readonly monitorType: number | string;
  readonly targetUrlOrHost: string;
  readonly expectedStatusCode: number;
  readonly expectedBodySubstring: string | null;
  readonly intervalSeconds: number;
  readonly timeoutSeconds: number;
  readonly sslWarningDays: number | null;
  readonly isEnabled: boolean;
  readonly lastStatus: number | string | null;
  readonly lastCheckedAt: string | null;
  readonly lastLatencyMs: number | null;
  readonly lastStatusCode: number | null;
  readonly lastError: string | null;
  readonly sslExpiresAt: string | null;
  readonly sslDaysRemaining: number | null;
  readonly consecutiveFailures: number;
  readonly uptimePercent24h: number | null;
  readonly recentChecks: readonly SyntheticCheckPointDto[];
  readonly createdAt: string;
  readonly modifiedAt: string;
}

export interface SyntheticMonitorDetailDto {
  readonly monitor: SyntheticMonitorSummaryDto;
  readonly checkHistory: readonly SyntheticCheckPointDto[];
}

export interface SaveSyntheticMonitorRequest {
  readonly name: string;
  readonly monitorType: number;
  readonly targetUrlOrHost: string;
  readonly expectedStatusCode: number;
  readonly expectedBodySubstring?: string | null;
  readonly intervalSeconds: number;
  readonly timeoutSeconds: number;
  readonly sslWarningDays?: number | null;
  readonly applicationId?: string | null;
  readonly isEnabled: boolean;
}

export interface NotificationChannelDto {
  readonly id: string;
  readonly name: string;
  readonly channelType: number | string;
  readonly isEnabled: boolean;
  readonly endpointUrl: string | null;
  readonly hasAccessTokenOrKey: boolean;
  readonly recipientOrUserKey: string | null;
  readonly smtpHost: string | null;
  readonly smtpPort: number | null;
  readonly smtpUsername: string | null;
  readonly smtpFromAddress: string | null;
  readonly smtpUseSsl: boolean;
  readonly minSeverity: number | string;
  readonly enableScheduledDigest: boolean;
  readonly digestDayOfWeek: number | string;
  readonly digestHourUtc: number;
  readonly lastTriggeredAt: string | null;
  readonly lastDeliveryStatus: string | null;
  readonly createdAt: string;
  readonly modifiedAt: string;
}

export interface SaveNotificationChannelRequest {
  readonly name: string;
  readonly channelType: number;
  readonly isEnabled: boolean;
  readonly endpointUrl?: string | null;
  readonly accessTokenOrKey?: string | null;
  readonly clearAccessTokenOrKey?: boolean;
  readonly recipientOrUserKey?: string | null;
  readonly smtpHost?: string | null;
  readonly smtpPort?: number | null;
  readonly smtpUsername?: string | null;
  readonly smtpFromAddress?: string | null;
  readonly smtpUseSsl: boolean;
  readonly minSeverity: number;
  readonly enableScheduledDigest: boolean;
  readonly digestDayOfWeek: number;
  readonly digestHourUtc: number;
}

export interface NotificationDeliveryLogDto {
  readonly id: string;
  readonly channelId: string;
  readonly channelName: string;
  readonly channelType: number | string;
  readonly eventType: number | string;
  readonly subject: string;
  readonly messageBody: string;
  readonly success: boolean;
  readonly responseSummary: string | null;
  readonly deliveredAt: string;
}

export interface NotificationDispatchResultDto {
  readonly channelsTargeted: number;
  readonly successCount: number;
  readonly failureCount: number;
  readonly subject: string;
  readonly bodyPreview: string;
  readonly deliveries: readonly NotificationDeliveryLogDto[];
}

export function formatAlarmSeverityLabel(value: number | string): string {
  switch (value) {
    case 0:
    case 'Info':
      return 'Info';
    case 1:
    case 'Warning':
      return 'Warning';
    case 2:
    case 'Critical':
      return 'Critical';
    default:
      return String(value);
  }
}

export function formatAlarmStatusLabel(value: number | string): string {
  switch (value) {
    case 0:
    case 'Triggered':
      return 'Triggered';
    case 1:
    case 'Acknowledged':
      return 'Acknowledged';
    case 2:
    case 'Resolved':
      return 'Resolved';
    default:
      return String(value);
  }
}

export function formatAlarmRuleTypeLabel(value: number | string): string {
  switch (value) {
    case 0:
    case 'ExploitProbeBurst':
      return 'Exploit Probe Burst';
    case 1:
    case 'AuthBruteForce':
      return 'Auth Brute-Force';
    case 2:
    case 'Http5xxSpike':
      return 'HTTP 5xx Spike';
    case 3:
    case 'NewOrRegressedException':
      return 'New / Regressed Exception';
    case 4:
    case 'HighP95Latency':
      return 'High P95 Latency';
    case 5:
    case 'ResourceSaturation':
      return 'Resource Saturation';
    case 6:
    case 'HeartbeatMissing':
      return 'Heartbeat Missing';
    case 7:
    case 'GpuThermalThreshold':
      return 'GPU Thermal Threshold';
    case 8:
    case 'SyntheticMonitorDown':
      return 'Synthetic Monitor Down';
    case 9:
    case 'SslCertificateExpiring':
      return 'TLS Cert Expiring';
    default:
      return String(value);
  }
}

export function formatSourceRoleLabel(value: number | string): string {
  switch (value) {
    case 0:
    case 'DotNetApi':
      return '.NET API';
    case 1:
    case 'AngularClient':
      return 'Browser SPA';
    case 2:
    case 'HostAgent':
      return 'Lenser.Agent';
    default:
      return String(value);
  }
}

export function formatSyntheticStatusLabel(value: number | string | null | undefined): string {
  switch (value) {
    case 0:
    case 'Up':
      return 'Up';
    case 1:
    case 'Degraded':
      return 'Degraded';
    case 2:
    case 'Down':
      return 'Down';
    case null:
    case undefined:
      return 'Pending';
    default:
      return String(value);
  }
}

export function formatNotificationChannelTypeLabel(value: number | string): string {
  switch (value) {
    case 0:
    case 'Ntfy':
      return 'ntfy';
    case 1:
    case 'SlackWebhook':
      return 'Slack Webhook';
    case 2:
    case 'Pushover':
      return 'Pushover';
    case 3:
    case 'SmtpEmail':
      return 'SMTP Email';
    case 4:
    case 'DiscordWebhook':
      return 'Discord Webhook';
    default:
      return String(value);
  }
}
