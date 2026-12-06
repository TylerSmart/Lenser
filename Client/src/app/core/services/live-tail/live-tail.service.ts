import { DestroyRef, Service, inject, signal } from '@angular/core';
import { HubConnection, HubConnectionBuilder, HubConnectionState } from '@microsoft/signalr';
import { Subject } from 'rxjs';
import { apiUrl } from '../../api/api-url';
import {
  DashboardLiveSnapshotDto,
  LiveDashboardRefreshSignalDto,
  LiveHostMetricUpdateDto,
  LiveTelemetryEventDto,
} from '../../models/observability.models';
import { AuthService } from '../auth/auth.service';

const MAX_EVENTS = 300;

export type LiveTailConnectionState = 'Disconnected' | 'Connecting' | 'Connected' | 'Reconnecting';

@Service()
export class LiveTailService {
  private readonly authService = inject(AuthService);
  private readonly destroyRef = inject(DestroyRef);

  private hubConnection: HubConnection | null = null;
  private startPromise: Promise<void> | null = null;
  private bufferedWhilePaused: LiveTelemetryEventDto[] = [];
  private readonly hostMetricSubject = new Subject<LiveHostMetricUpdateDto>();
  private readonly dashboardRefreshSubject = new Subject<LiveDashboardRefreshSignalDto>();
  private readonly reconnectedSubject = new Subject<void>();

  readonly events = signal<readonly LiveTelemetryEventDto[]>([]);
  readonly paused = signal<boolean>(false);
  readonly connectionState = signal<LiveTailConnectionState>('Disconnected');
  readonly latestAlarms = signal<readonly LiveTelemetryEventDto[]>([]);
  readonly hostMetric$ = this.hostMetricSubject.asObservable();
  readonly dashboardRefresh$ = this.dashboardRefreshSubject.asObservable();
  readonly reconnected$ = this.reconnectedSubject.asObservable();

  constructor() {
    this.destroyRef.onDestroy(() => {
      void this.disconnect();
    });
  }

  async connect(): Promise<void> {
    if (
      this.hubConnection &&
      (this.hubConnection.state === HubConnectionState.Connected ||
        this.hubConnection.state === HubConnectionState.Connecting ||
        this.hubConnection.state === HubConnectionState.Reconnecting)
    ) {
      return this.startPromise ?? Promise.resolve();
    }

    const token = this.authService.token();
    if (!token) {
      return;
    }

    this.connectionState.set('Connecting');
    const connection = new HubConnectionBuilder()
      .withUrl(apiUrl('/hubs/telemetry'), {
        accessTokenFactory: () => this.authService.token() ?? '',
        headers: { 'ngsw-bypass': 'true' },
      })
      .withAutomaticReconnect([1000, 3000, 5000, 10000])
      .build();

    connection.on('ReceiveTelemetryBatch', (batch: readonly LiveTelemetryEventDto[]) => {
      this.ingestIncomingBatch(batch);
    });

    connection.on('ReceiveDashboardRefreshSignal', (signal: LiveDashboardRefreshSignalDto) => {
      this.ingestDashboardRefreshSignal(signal);
    });

    connection.onreconnecting(() => this.connectionState.set('Reconnecting'));
    connection.onreconnected(() => {
      this.connectionState.set('Connected');
      this.reconnectedSubject.next();
    });
    connection.onclose(() => this.connectionState.set('Disconnected'));

    this.hubConnection = connection;
    this.startPromise = connection
      .start()
      .then(() => {
        this.connectionState.set('Connected');
      })
      .catch(() => {
        this.connectionState.set('Disconnected');
      })
      .finally(() => {
        this.startPromise = null;
      });

    await this.startPromise;
  }

  async disconnect(): Promise<void> {
    if (this.hubConnection) {
      const conn = this.hubConnection;
      this.hubConnection = null;
      try {
        await conn.stop();
      } catch {
        // Ignore stop errors on teardown
      }
    }
    this.connectionState.set('Disconnected');
  }

  togglePause(): void {
    const nextPaused = !this.paused();
    this.paused.set(nextPaused);
    if (!nextPaused && this.bufferedWhilePaused.length > 0) {
      const merged = [...this.bufferedWhilePaused, ...this.events()].slice(0, MAX_EVENTS);
      this.bufferedWhilePaused = [];
      this.events.set(merged);
    }
  }

  clear(): void {
    this.events.set([]);
    this.bufferedWhilePaused = [];
  }

  ingestIncomingBatch(batch: readonly LiveTelemetryEventDto[]): void {
    if (!batch || batch.length === 0) {
      return;
    }

    for (const evt of batch) {
      if ((evt.kind === 3 || evt.kind === 'HostMetric') && evt.hostMetric) {
        this.hostMetricSubject.next(evt.hostMetric);
      }
    }

    const alarms = batch.filter((e) => e.kind === 4 || e.kind === 'Alarm');
    if (alarms.length > 0) {
      this.latestAlarms.update((curr) => [...alarms, ...curr].slice(0, 10));
    }

    const ordered = [...batch].reverse();
    if (this.paused()) {
      this.bufferedWhilePaused = [...ordered, ...this.bufferedWhilePaused].slice(0, MAX_EVENTS);
      return;
    }

    this.events.update((curr) => [...ordered, ...curr].slice(0, MAX_EVENTS));
  }

  ingestDashboardRefreshSignal(signal: LiveDashboardRefreshSignalDto | null | undefined): void {
    if (!signal) {
      return;
    }
    this.dashboardRefreshSubject.next(signal);
  }

  async requestDashboardSnapshot(
    applicationIds: readonly string[] | null,
    environment: number | null,
    windowMinutes: number,
    bucketMinutes: number | null = null,
  ): Promise<DashboardLiveSnapshotDto | null> {
    if (!this.hubConnection || this.hubConnection.state !== HubConnectionState.Connected) {
      return null;
    }

    const idsArg = applicationIds && applicationIds.length > 0 ? [...applicationIds] : null;
    try {
      return await this.hubConnection.invoke<DashboardLiveSnapshotDto>(
        'GetDashboardSnapshot',
        idsArg,
        environment,
        windowMinutes,
        bucketMinutes,
      );
    } catch {
      return null;
    }
  }
}
