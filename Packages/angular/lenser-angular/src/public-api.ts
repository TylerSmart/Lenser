import { HttpEvent, HttpHandlerFn, HttpRequest, HttpResponse } from '@angular/common/http';
import {
  DOCUMENT,
  EnvironmentProviders,
  ErrorHandler,
  Injectable,
  InjectionToken,
  inject,
  makeEnvironmentProviders,
  provideAppInitializer,
} from '@angular/core';
import { NavigationEnd, NavigationStart, Router } from '@angular/router';
import { Observable, catchError, tap, throwError } from 'rxjs';

export interface LenserAngularConfig {
  readonly endpoint?: string;
  readonly ingestionKey?: string;
  readonly appVersion?: string;
  readonly captureConsole?: boolean;
  readonly minConsoleLevel?: 'warn' | 'error';
  readonly flushIntervalMs?: number;
  readonly tracePropagationTargets?: readonly (string | RegExp)[];
  readonly enabled?: boolean;
}

export interface LenserBreadcrumb {
  readonly timestamp: string;
  readonly category: string;
  readonly level: string;
  readonly message: string;
  readonly dataJson?: string;
}

export interface LenserBrowserSpan {
  readonly traceId: string;
  readonly spanId: string;
  readonly parentSpanId: string | null;
  readonly spanKind: number;
  readonly target: string;
  readonly operationName: string;
  readonly durationMs: number;
  readonly statusCode: number | null;
  readonly success: boolean;
  readonly timestamp: string;
}

export interface LenserBrowserLog {
  readonly sourceRole: number;
  readonly level: number;
  readonly category: string;
  readonly message: string;
  readonly traceId: string | null;
  readonly spanId: string | null;
  readonly timestamp: string;
}

export interface LenserBrowserException {
  readonly exceptionType: string;
  readonly message: string;
  readonly stackTrace: string | null;
  readonly breadcrumbsJson: string | null;
  readonly sourceRole: number;
  readonly traceId: string | null;
  readonly spanId: string | null;
  readonly browserUrl: string | null;
  readonly userAgent: string | null;
  readonly appVersion: string | null;
  readonly timestamp: string;
}

export interface LenserWebVitals {
  readonly lcpMs?: number;
  readonly inpMs?: number;
  readonly clsScore?: number;
  readonly routePath?: string;
  readonly timestamp: string;
}

export const LENSER_CONFIG = new InjectionToken<LenserAngularConfig>('LENSER_CONFIG');

const MAX_BREADCRUMBS = 25;

function randomHex(byteLength: number): string {
  const bytes = new Uint8Array(byteLength);
  if (typeof globalThis.crypto !== 'undefined' && globalThis.crypto.getRandomValues) {
    globalThis.crypto.getRandomValues(bytes);
  } else {
    for (let i = 0; i < byteLength; i++) {
      bytes[i] = Math.floor(Math.random() * 256);
    }
  }
  return Array.from(bytes, (b) => b.toString(16).padStart(2, '0')).join('');
}

@Injectable({ providedIn: 'root' })
export class LenserClientService {
  private readonly config = inject(LENSER_CONFIG, { optional: true }) ?? {};
  private readonly document = inject(DOCUMENT, { optional: true });
  private readonly router = inject(Router, { optional: true });

  private readonly breadcrumbs: LenserBreadcrumb[] = [];
  private spansQueue: LenserBrowserSpan[] = [];
  private logsQueue: LenserBrowserLog[] = [];
  private exceptionsQueue: LenserBrowserException[] = [];
  private webVitalsQueue: LenserWebVitals[] = [];

  private initialized = false;
  private isCapturingConsole = false;
  private flushTimerId: ReturnType<typeof setInterval> | null = null;
  private activeTraceId: string | null = null;
  private pendingInpMs: number | null = null;
  private pendingInpRoute: string | undefined = undefined;

  get endpoint(): string {
    return this.config.endpoint ?? '/api/_lenser/ingest';
  }

  get tracePropagationTargets(): readonly (string | RegExp)[] | undefined {
    return this.config.tracePropagationTargets;
  }

  get isEnabled(): boolean {
    return this.config.enabled !== false;
  }

  runWithoutConsoleCapture(fn: () => void): void {
    const prev = this.isCapturingConsole;
    this.isCapturingConsole = true;
    try {
      fn();
    } finally {
      this.isCapturingConsole = prev;
    }
  }

  initialize(): void {
    if (this.initialized || !this.isEnabled) {
      return;
    }
    this.initialized = true;

    this.hookWindowErrors();
    this.hookConsole();
    this.hookRouter();
    this.hookClicks();
    this.hookWebVitals();
    this.hookPageLifecycle();

    const intervalMs = Math.max(1000, this.config.flushIntervalMs ?? 4000);
    if (typeof globalThis.setInterval === 'function' && typeof globalThis.window !== 'undefined') {
      this.flushTimerId = globalThis.setInterval(() => {
        this.flush();
      }, intervalMs);
    }
  }

  destroy(): void {
    if (this.flushTimerId !== null) {
      globalThis.clearInterval(this.flushTimerId);
      this.flushTimerId = null;
    }
  }

  createTraceContext(): { traceId: string; spanId: string; traceparent: string } {
    const traceId = randomHex(16);
    const spanId = randomHex(8);
    this.activeTraceId = traceId;
    return {
      traceId,
      spanId,
      traceparent: `00-${traceId}-${spanId}-01`,
    };
  }

  addBreadcrumb(category: string, level: string, message: string, dataJson?: string): void {
    if (!this.isEnabled) return;
    if (this.breadcrumbs.length >= MAX_BREADCRUMBS) {
      this.breadcrumbs.shift();
    }
    this.breadcrumbs.push({
      timestamp: new Date().toISOString(),
      category,
      level,
      message: message.slice(0, 500),
      dataJson,
    });
  }

  getBreadcrumbs(): readonly LenserBreadcrumb[] {
    return [...this.breadcrumbs];
  }

  recordHttpSpan(span: LenserBrowserSpan): void {
    if (!this.isEnabled) return;
    this.spansQueue.push(span);
    this.addBreadcrumb('http', span.success ? 'info' : 'error', `${span.operationName} (${span.statusCode ?? 0})`);
  }

  captureLog(level: number, category: string, message: string): void {
    if (!this.isEnabled) return;
    this.logsQueue.push({
      sourceRole: 1,
      level,
      category,
      message,
      traceId: this.activeTraceId,
      spanId: null,
      timestamp: new Date().toISOString(),
    });
  }

  captureException(error: unknown, traceId?: string | null): void {
    if (!this.isEnabled) return;

    const normalized = this.normalizeError(error);
    const breadcrumbsSnapshot =
      this.breadcrumbs.length > 0 ? JSON.stringify(this.breadcrumbs) : null;

    this.exceptionsQueue.push({
      exceptionType: normalized.type,
      message: normalized.message,
      stackTrace: normalized.stack,
      breadcrumbsJson: breadcrumbsSnapshot,
      sourceRole: 1,
      traceId: traceId ?? this.activeTraceId,
      spanId: null,
      browserUrl: typeof globalThis.location !== 'undefined' ? globalThis.location.href : null,
      userAgent: typeof globalThis.navigator !== 'undefined' ? globalThis.navigator.userAgent : null,
      appVersion: this.config.appVersion ?? null,
      timestamp: new Date().toISOString(),
    });

    this.addBreadcrumb('error', 'error', `${normalized.type}: ${normalized.message}`);
  }

  drainPayload(): Record<string, unknown> | null {
    if (this.pendingInpMs !== null && this.pendingInpMs > 0) {
      this.webVitalsQueue.push({
        inpMs: this.pendingInpMs,
        routePath: this.pendingInpRoute,
        timestamp: new Date().toISOString(),
      });
      this.pendingInpMs = null;
    }

    if (
      this.spansQueue.length === 0 &&
      this.logsQueue.length === 0 &&
      this.exceptionsQueue.length === 0 &&
      this.webVitalsQueue.length === 0
    ) {
      return null;
    }

    const payload = {
      appVersion: this.config.appVersion ?? null,
      spans: this.spansQueue.length > 0 ? this.spansQueue : undefined,
      logs: this.logsQueue.length > 0 ? this.logsQueue : undefined,
      exceptions: this.exceptionsQueue.length > 0 ? this.exceptionsQueue : undefined,
      webVitals: this.webVitalsQueue.length > 0 ? this.webVitalsQueue : undefined,
    };

    this.spansQueue = [];
    this.logsQueue = [];
    this.exceptionsQueue = [];
    this.webVitalsQueue = [];
    return payload;
  }

  flush(useBeacon = false): void {
    if (!this.isEnabled) return;
    if (typeof globalThis.navigator !== 'undefined' && globalThis.navigator.onLine === false) {
      return;
    }

    const payload = this.drainPayload();
    if (!payload) return;

    const body = JSON.stringify(payload);
    const headers: Record<string, string> = { 'Content-Type': 'application/json' };
    if (this.config.ingestionKey) {
      headers['X-Lenser-Key'] = this.config.ingestionKey;
    }

    try {
      if (
        useBeacon &&
        !this.config.ingestionKey &&
        typeof globalThis.navigator !== 'undefined' &&
        typeof globalThis.navigator.sendBeacon === 'function'
      ) {
        const blob = new Blob([body], { type: 'application/json' });
        globalThis.navigator.sendBeacon(this.endpoint, blob);
        return;
      }

      if (typeof globalThis.fetch === 'function') {
        void globalThis
          .fetch(this.endpoint, {
            method: 'POST',
            headers,
            body,
            keepalive: true,
          })
          .catch(() => undefined);
      }
    } catch {
      // Never fail host app during telemetry flush
    }
  }

  private normalizeError(error: unknown): { type: string; message: string; stack: string | null } {
    if (error instanceof Error) {
      return {
        type: error.name || 'Error',
        message: error.message || 'Unhandled error',
        stack: error.stack ?? null,
      };
    }

    if (typeof error === 'object' && error !== null && 'rejection' in error) {
      return this.normalizeError((error as { rejection: unknown }).rejection);
    }

    return {
      type: 'Error',
      message: typeof error === 'string' ? error : JSON.stringify(error),
      stack: null,
    };
  }

  private hookWindowErrors(): void {
    if (typeof globalThis.addEventListener !== 'function') return;

    globalThis.addEventListener('error', (event: ErrorEvent) => {
      if (event.error) {
        this.captureException(event.error);
      } else if (event.message) {
        this.captureException(new Error(event.message));
      }
    });

    globalThis.addEventListener('unhandledrejection', (event: PromiseRejectionEvent) => {
      this.captureException(event.reason ?? new Error('Unhandled promise rejection'));
    });
  }

  private hookConsole(): void {
    if (this.config.captureConsole === false) return;

    const minLevel = this.config.minConsoleLevel ?? 'warn';
    const origWarn = console.warn.bind(console);
    const origError = console.error.bind(console);

    if (minLevel === 'warn') {
      console.warn = (...args: unknown[]) => {
        origWarn(...args);
        if (!this.isCapturingConsole) {
          this.isCapturingConsole = true;
          try {
            const msg = args.map((a) => String(a)).join(' ');
            this.captureLog(3, 'console.warn', msg);
            this.addBreadcrumb('console', 'warn', msg);
          } finally {
            this.isCapturingConsole = false;
          }
        }
      };
    }

    console.error = (...args: unknown[]) => {
      origError(...args);
      if (!this.isCapturingConsole) {
        this.isCapturingConsole = true;
        try {
          const msg = args.map((a) => String(a)).join(' ');
          this.captureLog(4, 'console.error', msg);
          this.addBreadcrumb('console', 'error', msg);
        } finally {
          this.isCapturingConsole = false;
        }
      }
    };
  }

  private hookRouter(): void {
    if (!this.router) return;
    let navStartMs = 0;

    this.router.events.subscribe((event) => {
      if (event instanceof NavigationStart) {
        navStartMs = typeof performance !== 'undefined' ? performance.now() : Date.now();
      } else if (event instanceof NavigationEnd) {
        const nowMs = typeof performance !== 'undefined' ? performance.now() : Date.now();
        const duration = navStartMs > 0 ? Math.max(0, nowMs - navStartMs) : 0;
        const traceId = this.activeTraceId ?? randomHex(16);
        this.spansQueue.push({
          traceId,
          spanId: randomHex(8),
          parentSpanId: null,
          spanKind: 3,
          target: 'angular-router',
          operationName: `NAV ${event.urlAfterRedirects}`,
          durationMs: Math.round(duration * 100) / 100,
          statusCode: 200,
          success: true,
          timestamp: new Date().toISOString(),
        });
        this.addBreadcrumb('navigation', 'info', `Navigated to ${event.urlAfterRedirects}`);
      }
    });
  }

  private hookClicks(): void {
    if (!this.document || typeof this.document.addEventListener !== 'function') return;

    this.document.addEventListener(
      'click',
      (event: Event) => {
        const target = event.target as HTMLElement | null;
        if (!target) return;
        const inputEl = target as HTMLInputElement;
        if (
          inputEl.tagName === 'INPUT' &&
          (inputEl.type === 'password' || inputEl.type === 'hidden')
        ) {
          this.addBreadcrumb('ui.click', 'info', 'Clicked sensitive input');
          return;
        }
        const interactive =
          (target.closest?.(
            'button, a, [role="button"], [data-testid], [aria-label]',
          ) as HTMLElement | null) ?? target;
        const label =
          interactive.getAttribute?.('aria-label') ||
          interactive.getAttribute?.('data-testid') ||
          extractReadableLabel(interactive) ||
          interactive.tagName?.toLowerCase();
        if (label) {
          this.addBreadcrumb('ui.click', 'info', `Clicked ${label}`);
        }
      },
      { passive: true, capture: true },
    );
  }

  private hookWebVitals(): void {
    if (typeof PerformanceObserver === 'undefined') return;
    try {
      const lcpClsObserver = new PerformanceObserver((list) => {
        for (const entry of list.getEntries()) {
          const routePath =
            typeof globalThis.location !== 'undefined' ? globalThis.location.pathname : undefined;
          if (entry.entryType === 'largest-contentful-paint') {
            this.webVitalsQueue.push({
              lcpMs: Math.round(entry.startTime * 100) / 100,
              routePath,
              timestamp: new Date().toISOString(),
            });
          } else if (entry.entryType === 'layout-shift') {
            const shift = entry as PerformanceEntry & { value?: number; hadRecentInput?: boolean };
            if (!shift.hadRecentInput && typeof shift.value === 'number') {
              this.webVitalsQueue.push({
                clsScore: Math.round(shift.value * 10000) / 10000,
                routePath,
                timestamp: new Date().toISOString(),
              });
            }
          }
        }
      });
      lcpClsObserver.observe({ type: 'largest-contentful-paint', buffered: true });
      lcpClsObserver.observe({ type: 'layout-shift', buffered: true });
    } catch {
      // Unsupported browser observer types are ignored safely
    }

    try {
      const inpObserver = new PerformanceObserver((list) => {
        const routePath =
          typeof globalThis.location !== 'undefined' ? globalThis.location.pathname : undefined;
        for (const entry of list.getEntries()) {
          const evtEntry = entry as PerformanceEntry & {
            duration?: number;
            interactionId?: number;
          };
          if (
            entry.entryType === 'event' &&
            typeof evtEntry.duration === 'number' &&
            (evtEntry.interactionId ?? 1) > 0
          ) {
            const rounded = Math.round(evtEntry.duration * 100) / 100;
            if (this.pendingInpMs === null || rounded > this.pendingInpMs) {
              this.pendingInpMs = rounded;
              this.pendingInpRoute = routePath;
            }
          }
        }
      });
      inpObserver.observe({
        type: 'event',
        buffered: true,
        durationThreshold: 40,
      } as PerformanceObserverInit);
    } catch {
      // Event Timing API may be unavailable in older browsers or test runners
    }
  }

  private hookPageLifecycle(): void {
    if (typeof globalThis.addEventListener !== 'function') return;

    globalThis.addEventListener('pagehide', () => this.flush(true));
    if (this.document && typeof this.document.addEventListener === 'function') {
      this.document.addEventListener('visibilitychange', () => {
        if (this.document?.visibilityState === 'hidden') {
          this.flush(true);
        }
      });
    }
  }
}

@Injectable()
export class LenserErrorHandler implements ErrorHandler {
  private readonly lenser = inject(LenserClientService);

  handleError(error: unknown): void {
    this.lenser.captureException(error);
    this.lenser.runWithoutConsoleCapture(() => console.error(error));
  }
}

export function shouldPropagateTrace(
  url: string,
  targets?: readonly (string | RegExp)[],
): boolean {
  if (!url) return false;
  if (!url.startsWith('http://') && !url.startsWith('https://') && !url.startsWith('//')) {
    return true;
  }
  if (typeof globalThis.location !== 'undefined' && globalThis.location.origin) {
    try {
      const resolved = new URL(url, globalThis.location.origin);
      if (resolved.origin === globalThis.location.origin) {
        return true;
      }
    } catch {
      // Ignore invalid URL
    }
  }
  if (targets && targets.length > 0) {
    return targets.some((target) =>
      typeof target === 'string' ? url.includes(target) : target.test(url),
    );
  }
  return false;
}

export function lenserInterceptor(
  req: HttpRequest<unknown>,
  next: HttpHandlerFn,
): Observable<HttpEvent<unknown>> {
  const lenser = inject(LenserClientService, { optional: true });
  if (!lenser || !lenser.isEnabled || shouldSkipUrl(req.url, lenser.endpoint)) {
    return next(req);
  }

  const startedAt = typeof performance !== 'undefined' ? performance.now() : Date.now();
  const startedAtIso = new Date().toISOString();
  const trace = lenser.createTraceContext();
  const canPropagate =
    !req.headers.has('traceparent') &&
    shouldPropagateTrace(req.url, lenser.tracePropagationTargets);
  const tracedReq = canPropagate
    ? req.clone({ setHeaders: { traceparent: trace.traceparent } })
    : req;

  return next(tracedReq).pipe(
    tap((event) => {
      if (event instanceof HttpResponse) {
        const durationMs =
          (typeof performance !== 'undefined' ? performance.now() : Date.now()) - startedAt;
        lenser.recordHttpSpan({
          traceId: trace.traceId,
          spanId: trace.spanId,
          parentSpanId: null,
          spanKind: 2,
          target: resolveTarget(req.url),
          operationName: `${req.method} ${resolvePath(req.url)}`,
          durationMs: Math.round(Math.max(0, durationMs) * 100) / 100,
          statusCode: event.status,
          success: event.status < 400,
          timestamp: startedAtIso,
        });
      }
    }),
    catchError((err: unknown) => {
      const durationMs =
        (typeof performance !== 'undefined' ? performance.now() : Date.now()) - startedAt;
      const statusCode =
        typeof err === 'object' && err !== null && 'status' in err
          ? Number((err as { status: unknown }).status)
          : 0;
      lenser.recordHttpSpan({
        traceId: trace.traceId,
        spanId: trace.spanId,
        parentSpanId: null,
        spanKind: 2,
        target: resolveTarget(req.url),
        operationName: `${req.method} ${resolvePath(req.url)}`,
        durationMs: Math.round(Math.max(0, durationMs) * 100) / 100,
        statusCode: Number.isFinite(statusCode) ? statusCode : 0,
        success: false,
        timestamp: startedAtIso,
      });
      return throwError(() => err);
    }),
  );
}

export function provideLenser(config: LenserAngularConfig = {}): EnvironmentProviders {
  return makeEnvironmentProviders([
    { provide: LENSER_CONFIG, useValue: config },
    LenserClientService,
    { provide: ErrorHandler, useClass: LenserErrorHandler },
    provideAppInitializer(() => {
      inject(LenserClientService).initialize();
    }),
  ]);
}

function shouldSkipUrl(url: string, relayEndpoint: string): boolean {
  return (
    url.includes('/_lenser/ingest') ||
    url.includes('/api/ingest') ||
    (relayEndpoint.length > 0 && url.includes(relayEndpoint))
  );
}

function resolveTarget(url: string): string {
  try {
    if (url.startsWith('http://') || url.startsWith('https://')) {
      return new URL(url).host;
    }
  } catch {
    // Fallback
  }
  return typeof globalThis.location !== 'undefined' ? globalThis.location.host : 'api';
}

function extractReadableLabel(el: HTMLElement): string {
  const clone = el.cloneNode?.(true) as HTMLElement | undefined;
  if (clone && typeof clone.querySelectorAll === 'function') {
    for (const icon of Array.from(clone.querySelectorAll('mat-icon'))) {
      icon.remove();
    }
    const cleaned = clone.textContent?.replace(/\s+/g, ' ').trim();
    if (cleaned) {
      return cleaned.slice(0, 60);
    }
  }
  return el.textContent?.replace(/\s+/g, ' ').trim()?.slice(0, 60) ?? '';
}

function resolvePath(url: string): string {
  try {
    if (url.startsWith('http://') || url.startsWith('https://')) {
      return new URL(url).pathname;
    }
  } catch {
    // Fallback
  }
  return url.split('?')[0];
}
