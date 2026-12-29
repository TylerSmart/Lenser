import {
  ExceptionIssueDetailDto,
  TraceWaterfallDto,
  formatIssueStatusLabel,
  formatLogLevelLabel,
  formatSourceRoleLabel,
} from '../models/observability.models';

export function formatIssueAiDebugBrief(
  detail: ExceptionIssueDetailDto,
  occurrenceIndex = 0,
): string {
  const { issue } = detail;
  const occ =
    detail.recentOccurrences[occurrenceIndex] ??
    detail.latestOccurrence ??
    detail.recentOccurrences[0] ??
    null;

  const lines: string[] = [
    `## Exception Issue: ${issue.exceptionType}`,
    `- **Title:** ${issue.title}`,
    `- **Application:** ${issue.applicationName} (${formatSourceRoleLabel(issue.sourceRole)})`,
    `- **Status:** ${formatIssueStatusLabel(issue.status)}${issue.isRegressed ? ` (Regressed ×${issue.regressionCount.toLocaleString('en-US')})` : ''}`,
    `- **Occurrences:** ${issue.occurrenceCount.toLocaleString('en-US')} (Last seen: ${issue.lastSeenAt})`,
  ];

  if (issue.culprit) {
    lines.push(`- **Culprit:** \`${issue.culprit}\``);
  }
  if (issue.lastSeenVersion) {
    lines.push(`- **Version:** ${issue.lastSeenVersion}`);
  }

  if (occ) {
    lines.push('');
    lines.push(`### Occurrence Context (${occ.timestamp})`);
    if (occ.traceId) lines.push(`- **TraceId:** \`${occ.traceId}\``);
    if (occ.requestPath) lines.push(`- **Request Path:** \`${occ.requestPath}\``);
    if (occ.browserUrl) lines.push(`- **Browser URL:** \`${occ.browserUrl}\``);
    if (occ.appVersion) lines.push(`- **App Version:** \`${occ.appVersion}\``);
    if (occ.message) lines.push(`- **Message:** ${occ.message}`);

    const frames = occ.frames ?? [];
    const inAppFrames = frames.filter((f) => f.isInApp);
    const displayFrames = (inAppFrames.length > 0 ? inAppFrames : frames).slice(0, 12);

    if (displayFrames.length > 0) {
      lines.push('');
      lines.push('### Top Stack Frames');
      lines.push('```text');
      for (const frame of displayFrames) {
        const loc = frame.filePath
          ? `${frame.filePath}${frame.lineNumber ? ':' + frame.lineNumber : ''}`
          : '';
        const resolved = frame.isResolved ? ' [source-mapped]' : '';
        lines.push(`at ${frame.functionName || '<anonymous>'} (${loc})${resolved}`);
        if (frame.contextLine) {
          lines.push(`  > ${frame.contextLine.trim()}`);
        }
      }
      lines.push('```');
    } else if (occ.stackTrace) {
      lines.push('');
      lines.push('### Raw Stack Trace');
      lines.push('```text');
      lines.push(occ.stackTrace.slice(0, 2500));
      lines.push('```');
    }

    if (occ.innerExceptionsJson) {
      lines.push('');
      lines.push('### Inner Exceptions');
      lines.push('```json');
      lines.push(occ.innerExceptionsJson.slice(0, 1500));
      lines.push('```');
    }
  }

  return lines.join('\n');
}

export function formatTraceAiDebugBrief(waterfall: TraceWaterfallDto): string {
  const lines: string[] = [
    `## Distributed Trace Debug Brief`,
    `- **TraceId:** \`${waterfall.traceId}\``,
    `- **Started:** ${waterfall.startedAt}`,
    `- **Total Duration:** ${waterfall.totalDurationMs.toLocaleString('en-US', { minimumFractionDigits: 2, maximumFractionDigits: 2 })} ms`,
    `- **Spans:** ${waterfall.spanCount.toLocaleString('en-US')} (${waterfall.errorCount.toLocaleString('en-US')} errors)`,
  ];

  const suspects = waterfall.nPlusOneSuspects ?? [];
  if (suspects.length > 0) {
    lines.push('');
    lines.push('### N+1 SQL Suspects');
    for (const s of suspects) {
      lines.push(
        `- **${s.executionCount.toLocaleString('en-US')}× (${s.totalDurationMs.toLocaleString('en-US', { minimumFractionDigits: 1, maximumFractionDigits: 1 })} ms):** \`${s.normalizedSql}\``,
      );
    }
  }

  const exceptions = waterfall.exceptions ?? [];
  if (exceptions.length > 0) {
    lines.push('');
    lines.push('### Correlated Exceptions');
    for (const ex of exceptions) {
      lines.push(
        `- **${ex.exceptionType}:** ${ex.message}${ex.culprit ? ` (\`${ex.culprit}\`)` : ''}`,
      );
    }
  }

  const importantSpans = waterfall.nodes
    .filter(
      (n) => !n.success || (n.statusCode !== null && n.statusCode >= 400) || n.durationMs >= 200,
    )
    .slice(0, 15);
  const shownSpans = importantSpans.length > 0 ? importantSpans : waterfall.nodes.slice(0, 12);

  if (shownSpans.length > 0) {
    lines.push('');
    lines.push('### Key / Slow / Failed Spans');
    for (const node of shownSpans) {
      const status = node.statusCode
        ? ` [HTTP ${node.statusCode}]`
        : !node.success
          ? ' [FAILED]'
          : '';
      lines.push(
        `- \`[${node.kind}]\` **${node.operationName}**${node.target ? ` (${node.target})` : ''}${status} — ${node.durationMs.toLocaleString('en-US', { minimumFractionDigits: 1, maximumFractionDigits: 1 })} ms`,
      );
    }
  }

  const errLogs = waterfall.logs.filter((l) => {
    const label = formatLogLevelLabel(l.level);
    return label === 'Warning' || label === 'Error' || label === 'Critical';
  });
  if (errLogs.length > 0) {
    lines.push('');
    lines.push('### Warning / Error Logs');
    for (const log of errLogs.slice(0, 12)) {
      lines.push(`- **[${formatLogLevelLabel(log.level)}] ${log.category}:** ${log.message}`);
    }
  }

  return lines.join('\n');
}
