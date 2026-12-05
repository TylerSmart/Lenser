export type ApplicationEnvironment = 'Production' | 'Staging' | 'Development' | 0 | 1 | 2;
export type ApplicationHealthStatus =
  'Healthy' | 'Warning' | 'Critical' | 'Offline' | 0 | 1 | 2 | 3;
export type IngestionKeyType = 'BackendOrRelay' | 'PublicBrowser' | 0 | 1;
export type TelemetrySourceRole = 'DotNetApi' | 'AngularClient' | 'HostAgent' | 0 | 1 | 2;
export type TelemetryLogLevel =
  'Trace' | 'Debug' | 'Information' | 'Warning' | 'Error' | 'Critical' | 0 | 1 | 2 | 3 | 4 | 5;
export type TimeRangePreset = '15m' | '1h' | '6h' | '24h' | '7d' | '30d' | '90d';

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
}

export interface RetentionPurgeResultDto {
  readonly deletedLogs: number;
  readonly deletedSpans: number;
  readonly deletedRequests: number;
  readonly totalDeleted: number;
  readonly purgedAt: string;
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

export interface ExceptionIssueDetailDto {
  readonly issue: ExceptionIssueSummaryDto;
  readonly latestOccurrence: ExceptionOccurrenceDto | null;
  readonly recentOccurrences: readonly ExceptionOccurrenceDto[];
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
