import { ExceptionIssueDetailDto, TraceWaterfallDto } from '../models/observability.models';
import { formatIssueAiDebugBrief, formatTraceAiDebugBrief } from './ai-debug-brief';

describe('ai-debug-brief', () => {
  it('formats an ExceptionIssueDetailDto into actionable Markdown', () => {
    const detail: ExceptionIssueDetailDto = {
      issue: {
        id: 'i-1',
        applicationId: 'a-1',
        applicationName: 'Orders API',
        fingerprintHash: 'fp',
        exceptionType: 'InvalidOperationException',
        title: 'InvalidOperationException: Timeout awaiting lock',
        culprit: 'CheckoutService.ChargeAsync (CheckoutService.cs:42)',
        sourceRole: 0,
        status: 0,
        isRegressed: true,
        regressionCount: 2,
        occurrenceCount: 15,
        resolvedInVersion: '1.0.0',
        lastSeenVersion: '1.1.0',
        firstSeenAt: '2026-12-27T00:00:00Z',
        lastSeenAt: '2026-12-28T01:00:00Z',
      },
      latestOccurrence: null,
      recentOccurrences: [
        {
          id: 'o-1',
          exceptionIssueId: 'i-1',
          traceId: '0123456789abcdef0123456789abcdef',
          inboundRequestId: 'r-1',
          sourceRole: 0,
          exceptionType: 'InvalidOperationException',
          message: 'Timeout awaiting lock',
          stackTrace: null,
          frames: [
            {
              rawFrame: 'at CheckoutService.ChargeAsync() in CheckoutService.cs:42',
              functionName: 'CheckoutService.ChargeAsync',
              filePath: 'CheckoutService.cs',
              lineNumber: 42,
              columnNumber: null,
              isResolved: true,
              isInApp: true,
              preContext: null,
              contextLine: 'await gate.WaitAsync();',
              postContext: null,
            },
          ],
          innerExceptionsJson: '[{"exceptionType":"TimeoutException","message":"Redis timeout"}]',
          breadcrumbsJson: null,
          requestPath: '/api/checkout',
          browserUrl: null,
          clientIp: '10.0.0.2',
          userAgent: null,
          appVersion: '1.1.0',
          timestamp: '2026-12-28T01:00:00Z',
        },
      ],
    };

    const md = formatIssueAiDebugBrief(detail, 0);
    expect(md).toContain('InvalidOperationException');
    expect(md).toContain('CheckoutService.cs:42');
    expect(md).toContain('await gate.WaitAsync();');
    expect(md).toContain('Redis timeout');
  });

  it('formats a TraceWaterfallDto with N+1 suspects, exceptions, and error logs', () => {
    const wf: TraceWaterfallDto = {
      traceId: '0123456789abcdef0123456789abcdef',
      startedAt: '2026-12-28T01:00:00Z',
      totalDurationMs: 420.5,
      spanCount: 5,
      errorCount: 1,
      nodes: [
        {
          spanId: 's-1',
          parentSpanId: null,
          depth: 0,
          kind: 'InboundRequest',
          applicationId: 'a-1',
          applicationName: 'Orders API',
          operationName: 'POST /api/orders',
          target: '/api/orders',
          method: 'POST',
          statusCode: 500,
          success: false,
          timestamp: '2026-12-28T01:00:00Z',
          startOffsetMs: 0,
          durationMs: 420.5,
          metadataJson: null,
          inboundRequestId: 'r-1',
        },
      ],
      logs: [
        {
          id: 'l-1',
          applicationId: 'a-1',
          applicationName: 'Orders API',
          sourceRole: 0,
          level: 4,
          category: 'OrdersController',
          message: 'Payment gateway rejected charge',
          messageTemplate: null,
          propertiesJson: null,
          traceId: '0123456789abcdef0123456789abcdef',
          spanId: 's-1',
          appVersion: '1.1.0',
          timestamp: '2026-12-28T01:00:00Z',
        },
      ],
      nPlusOneSuspects: [
        {
          normalizedSql: 'SELECT * FROM OrderItems WHERE OrderId = ?',
          executionCount: 4,
          totalDurationMs: 85.2,
          spanIds: ['s-2', 's-3', 's-4', 's-5'],
        },
      ],
      exceptions: [
        {
          occurrenceId: 'o-1',
          issueId: 'i-1',
          exceptionType: 'HttpRequestException',
          message: '502 Bad Gateway',
          spanId: 's-1',
          culprit: 'PaymentsClient',
          timestamp: '2026-12-28T01:00:00Z',
        },
      ],
    };

    const md = formatTraceAiDebugBrief(wf);
    expect(md).toContain('N+1 SQL Suspects');
    expect(md).toContain('SELECT * FROM OrderItems');
    expect(md).toContain('502 Bad Gateway');
    expect(md).toContain('Payment gateway rejected charge');
  });

  it('formats large counts and durations with commas', () => {
    const issueDetail: ExceptionIssueDetailDto = {
      issue: {
        id: 'i-big',
        applicationId: 'a-1',
        applicationName: 'Orders API',
        fingerprintHash: 'fp',
        exceptionType: 'InvalidOperationException',
        title: 'InvalidOperationException: Timeout',
        culprit: null,
        sourceRole: 0,
        status: 0,
        isRegressed: true,
        regressionCount: 1234,
        occurrenceCount: 15234,
        resolvedInVersion: null,
        lastSeenVersion: null,
        firstSeenAt: '2026-12-27T00:00:00Z',
        lastSeenAt: '2026-12-28T01:00:00Z',
      },
      latestOccurrence: null,
      recentOccurrences: [],
    };
    const issueMd = formatIssueAiDebugBrief(issueDetail, 0);
    expect(issueMd).toContain('Regressed ×1,234');
    expect(issueMd).toContain('**Occurrences:** 15,234');

    const wf: TraceWaterfallDto = {
      traceId: '0123456789abcdef0123456789abcdef',
      startedAt: '2026-12-28T01:00:00Z',
      totalDurationMs: 1420.5,
      spanCount: 1050,
      errorCount: 1002,
      nodes: [
        {
          spanId: 's-1',
          parentSpanId: null,
          depth: 0,
          kind: 'InboundRequest',
          applicationId: 'a-1',
          applicationName: 'Orders API',
          operationName: 'POST /api/orders',
          target: '/api/orders',
          method: 'POST',
          statusCode: 500,
          success: false,
          timestamp: '2026-12-28T01:00:00Z',
          startOffsetMs: 0,
          durationMs: 1420.5,
          metadataJson: null,
          inboundRequestId: 'r-1',
        },
      ],
      logs: [],
      nPlusOneSuspects: [
        {
          normalizedSql: 'SELECT * FROM OrderItems WHERE OrderId = ?',
          executionCount: 1200,
          totalDurationMs: 2450.2,
          spanIds: ['s-2'],
        },
      ],
      exceptions: [],
    };
    const traceMd = formatTraceAiDebugBrief(wf);
    expect(traceMd).toContain('1,420.50 ms');
    expect(traceMd).toContain('1,050 (1,002 errors)');
    expect(traceMd).toContain('1,200× (2,450.2 ms)');
    expect(traceMd).toContain('— 1,420.5 ms');
  });
});
