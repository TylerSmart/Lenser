import {
  Component,
  DestroyRef,
  ElementRef,
  afterRenderEffect,
  computed,
  effect,
  inject,
  signal,
  untracked,
} from '@angular/core';
import { takeUntilDestroyed, toSignal } from '@angular/core/rxjs-interop';
import { MatBadgeModule } from '@angular/material/badge';
import { MatButtonModule } from '@angular/material/button';
import { MatRippleModule } from '@angular/material/core';
import { MatDialog } from '@angular/material/dialog';
import { MatDividerModule } from '@angular/material/divider';
import { MatFormFieldModule } from '@angular/material/form-field';
import { MatIconModule } from '@angular/material/icon';
import { MatInputModule } from '@angular/material/input';
import { MatMenuModule } from '@angular/material/menu';
import { MatSelectChange, MatSelectModule } from '@angular/material/select';
import { MatToolbarModule } from '@angular/material/toolbar';
import { MatTooltipModule } from '@angular/material/tooltip';
import {
  ActivatedRouteSnapshot,
  NavigationEnd,
  Router,
  RouterLink,
  RouterLinkActive,
  RouterOutlet,
} from '@angular/router';
import { Subject, Subscription, auditTime, catchError, filter, map, of, startWith } from 'rxjs';
import { APP_BRAND_ICON, APP_BRAND_MARK_SRC, APP_NAME } from '../../../app.branding';
import { TimeGranularityPreset, TimeRangePreset } from '../../../core/models/observability.models';
import { AccountService } from '../../../core/services/account/account.service';
import { AlarmService } from '../../../core/services/alarm/alarm.service';
import { AuthService } from '../../../core/services/auth/auth.service';
import { IssueService } from '../../../core/services/issue/issue.service';
import { LiveTailService } from '../../../core/services/live-tail/live-tail.service';
import { ObservabilityContextService } from '../../../core/services/observability-context/observability-context.service';
import { PwaService } from '../../../core/services/pwa/pwa.service';
import { ThemeMode, ThemeService } from '../../../core/services/theme/theme.service';
import { NotificationBellComponent } from '../../notifications/notification-bell/notification-bell.component';
import { GlobalSearchDialogComponent } from '../global-search-dialog/global-search-dialog.component';

const THEME_ICONS: Record<ThemeMode, string> = {
  light: 'light_mode',
  dark: 'dark_mode',
  system: 'brightness_auto',
};

const THEME_LABELS: Record<ThemeMode, string> = {
  light: 'Light',
  dark: 'Dark',
  system: 'System',
};

const TIME_RANGES: readonly TimeRangePreset[] = [
  '15m',
  '1h',
  '6h',
  '24h',
  '7d',
  '30d',
  '90d',
  'custom',
];

function hasFullWidthData(route: ActivatedRouteSnapshot): boolean {
  let current: ActivatedRouteSnapshot | null = route;
  while (current) {
    if (current.data['fullWidth'] === true) {
      return true;
    }
    current = current.firstChild;
  }
  return false;
}

@Component({
  imports: [
    RouterOutlet,
    RouterLink,
    RouterLinkActive,
    MatBadgeModule,
    MatButtonModule,
    MatFormFieldModule,
    MatIconModule,
    MatInputModule,
    MatMenuModule,
    MatRippleModule,
    MatSelectModule,
    MatToolbarModule,
    MatTooltipModule,
    MatDividerModule,
    NotificationBellComponent,
  ],
  selector: 'app-shell',
  templateUrl: './app-shell.component.html',
  styleUrl: './app-shell.component.scss',
  host: {
    '(window:keydown)': 'onGlobalKeydown($event)',
  },
})
export class AppShellComponent {
  protected readonly appName = APP_NAME;
  protected readonly brandIcon = APP_BRAND_ICON;
  protected readonly brandMarkSrc = APP_BRAND_MARK_SRC;
  protected readonly timeRanges = TIME_RANGES;
  protected readonly allAppsSentinel = '__ALL__';
  protected readonly accountService = inject(AccountService);
  protected readonly authService = inject(AuthService);
  protected readonly contextService = inject(ObservabilityContextService);
  protected readonly liveTailService = inject(LiveTailService);
  protected readonly themeService = inject(ThemeService);
  protected readonly pwaService = inject(PwaService);
  private readonly issueService = inject(IssueService, { optional: true });
  private readonly alarmService = inject(AlarmService, { optional: true });
  private readonly dialog = inject(MatDialog);
  private readonly router = inject(Router);
  private readonly destroyRef = inject(DestroyRef);
  private readonly hostRef = inject(ElementRef<HTMLElement>);

  protected readonly isRemountingOutlet = signal<boolean>(false);
  protected readonly isAppSelectionCleared = signal<boolean>(false);
  protected readonly dismissedAlarmIds = signal<ReadonlySet<string>>(new Set());
  protected readonly openIssueCount = signal<number>(0);
  protected readonly activeIncidentCount = signal<number>(0);
  private readonly navCountRefreshTrigger$ = new Subject<void>();
  private navIssuesSub: Subscription | null = null;
  private navAlarmsSub: Subscription | null = null;
  private remountTimerId: ReturnType<typeof setTimeout> | null = null;

  protected readonly activeAlarmBanner = computed(() => {
    const dismissed = this.dismissedAlarmIds();
    return this.liveTailService.latestAlarms().find((a) => !dismissed.has(a.id)) ?? null;
  });

  constructor() {
    this.contextService.loadApplications();

    if (typeof navigator === 'undefined' || navigator.onLine !== false) {
      void this.liveTailService.connect();
    }

    afterRenderEffect(() => {
      this.openIssueCount();
      this.activeIncidentCount();
      const root = this.hostRef.nativeElement;
      root
        .querySelector('.desktop-nav .nav-issues-link .mat-badge-content')
        ?.setAttribute('data-testid', 'nav-issues-count');
      root
        .querySelector('.desktop-nav .nav-alarms-link .mat-badge-content')
        ?.setAttribute('data-testid', 'nav-alarms-count');
    });

    effect(() => {
      const appIds = this.contextService.selectedApplicationIds();
      const env = this.contextService.selectedEnvironment?.() ?? null;
      const isAuth = this.authService.isAuthenticated();
      if (!isAuth) {
        this.openIssueCount.set(0);
        this.activeIncidentCount.set(0);
        return;
      }
      untracked(() => this.refreshNavCounts(appIds, env));
    });

    this.navCountRefreshTrigger$
      .pipe(auditTime(1500), takeUntilDestroyed(this.destroyRef))
      .subscribe(() => {
        if (this.authService.isAuthenticated()) {
          this.refreshNavCounts(
            this.contextService.selectedApplicationIds(),
            this.contextService.selectedEnvironment?.() ?? null,
          );
        }
      });

    this.liveTailService.dashboardRefresh$
      ?.pipe(takeUntilDestroyed(this.destroyRef))
      .subscribe((sig) => {
        if (!this.authService.isAuthenticated() || sig?.affectsBadgeCounts !== true) {
          return;
        }
        const selectedIds = this.contextService.selectedApplicationIds();
        if (
          selectedIds.length > 0 &&
          sig.applicationId &&
          !selectedIds.includes(sig.applicationId)
        ) {
          return;
        }
        this.navCountRefreshTrigger$.next();
      });

    this.authService.backendRecovered$
      ?.pipe(takeUntilDestroyed(this.destroyRef))
      .subscribe((bootedWhileOffline) => {
        if (bootedWhileOffline && this.dialog.openDialogs.length === 0) {
          this.remountActiveView();
        }
      });

    this.destroyRef.onDestroy(() => {
      if (this.remountTimerId !== null) {
        clearTimeout(this.remountTimerId);
        this.remountTimerId = null;
      }
      this.navIssuesSub?.unsubscribe();
      this.navAlarmsSub?.unsubscribe();
    });
  }

  protected readonly isFullWidthRoute = toSignal(
    this.router.events.pipe(
      filter((event) => event instanceof NavigationEnd),
      startWith(null),
      map(() => hasFullWidthData(this.router.routerState.snapshot.root)),
    ),
    { initialValue: false },
  );

  protected readonly hideContextBar = toSignal(
    this.router.events.pipe(
      filter((event) => event instanceof NavigationEnd),
      startWith(null),
      map(() => ['/settings', '/monitors'].some((prefix) => this.router.url.startsWith(prefix))),
    ),
    { initialValue: false },
  );

  protected readonly isMobileOverflowRouteActive = toSignal(
    this.router.events.pipe(
      filter((event) => event instanceof NavigationEnd),
      startWith(null),
      map(() =>
        ['/traces', '/monitors', '/live-tail', '/security', '/applications'].some((prefix) =>
          this.router.url.startsWith(prefix),
        ),
      ),
    ),
    { initialValue: false },
  );

  protected readonly themeIcon = computed(() => THEME_ICONS[this.themeService.mode()]);
  protected readonly themeLabel = computed(() => THEME_LABELS[this.themeService.mode()]);

  protected readonly isAllAppsChecked = computed<boolean>(() => {
    const allIds = this.contextService.applications().map((a) => a.id);
    const selected = this.contextService.selectedApplicationIds();
    if (selected.length > 0) {
      return allIds.length > 0 && allIds.every((id) => selected.includes(id));
    }
    return !this.isAppSelectionCleared();
  });

  protected readonly selectedAppSelectValues = computed<string[]>(() => {
    const allIds = this.contextService.applications().map((a) => a.id);
    const selected = this.contextService.selectedApplicationIds();
    if (this.isAllAppsChecked()) {
      return [this.allAppsSentinel, ...allIds];
    }
    if (selected.length > 0) {
      return [...selected];
    }
    return [];
  });

  protected readonly selectedAppsTriggerLabel = computed<string>(() => {
    if (this.isAllAppsChecked()) {
      return 'All Applications';
    }
    const ids = this.contextService.selectedApplicationIds();
    if (ids.length === 0) {
      return 'Select applications…';
    }
    const appMap = new Map(this.contextService.applications().map((a) => [a.id, a.name]));
    const names = ids.map((id) => appMap.get(id) ?? 'Application');
    if (names.length === 1) {
      return names[0];
    }
    if (names.length === 2) {
      return `${names[0]}, ${names[1]}`;
    }
    return `${names[0]}, ${names[1]} +${names.length - 2}`;
  });

  onAppSelectionChange(event: MatSelectChange): void {
    const rawValues: string[] = Array.isArray(event.value) ? event.value : [];
    const allIds = this.contextService.applications().map((a) => a.id);
    const wasAllChecked = this.isAllAppsChecked();
    const hasSentinel = rawValues.includes(this.allAppsSentinel);
    const realIds = rawValues.filter((v) => v && v !== this.allAppsSentinel);

    if (wasAllChecked && !hasSentinel) {
      this.isAppSelectionCleared.set(true);
      this.contextService.setApplications([]);
      event.source.value = [];
      return;
    }

    if (!wasAllChecked && hasSentinel) {
      this.isAppSelectionCleared.set(false);
      this.contextService.setApplications([]);
      event.source.value = [this.allAppsSentinel, ...allIds];
      return;
    }

    if (realIds.length === 0) {
      this.isAppSelectionCleared.set(true);
      this.contextService.setApplications([]);
      event.source.value = [];
      return;
    }

    if (!wasAllChecked && allIds.length > 0 && allIds.every((id) => realIds.includes(id))) {
      this.isAppSelectionCleared.set(false);
      this.contextService.setApplications([]);
      event.source.value = [this.allAppsSentinel, ...allIds];
      return;
    }

    this.isAppSelectionCleared.set(false);
    this.contextService.setApplications(realIds);
    event.source.value = realIds;
  }

  onAppSelectOpenedChange(opened: boolean): void {
    if (!opened && this.isAppSelectionCleared()) {
      this.isAppSelectionCleared.set(false);
      this.contextService.setApplications([]);
    }
  }

  onEnvironmentChange(env: number | string | null): void {
    this.contextService.setEnvironment?.(
      env === '' || env === null || env === undefined ? null : Number(env),
    );
  }

  onTimeRangeSelectionChange(range: TimeRangePreset): void {
    this.contextService.setTimeRange(range);
  }

  onCustomFromEvent(event: Event): void {
    this.onCustomFromChange((event.target as HTMLInputElement).value);
  }

  onCustomToEvent(event: Event): void {
    this.onCustomToChange((event.target as HTMLInputElement).value);
  }

  onCustomFromChange(value: string): void {
    const to = this.contextService.customTo?.() ?? '';
    this.contextService.setCustomRange?.(value, to);
  }

  onCustomToChange(value: string): void {
    const from = this.contextService.customFrom?.() ?? '';
    this.contextService.setCustomRange?.(from, value);
  }

  onGranularitySelectionChange(granularity: TimeGranularityPreset): void {
    this.contextService.setGranularity(granularity);
  }

  onGlobalKeydown(event: KeyboardEvent): void {
    if ((event.ctrlKey || event.metaKey) && !event.altKey && event.key.toLowerCase() === 'k') {
      event.preventDefault();
      this.openGlobalSearch();
    }
  }

  openGlobalSearch(): void {
    const existing = this.dialog.openDialogs?.find(
      (d) => d.componentInstance instanceof GlobalSearchDialogComponent,
    );
    if (existing) {
      existing.close();
      return;
    }

    this.dialog.open(GlobalSearchDialogComponent, {
      width: '620px',
      maxWidth: '95vw',
      position: { top: 'min(8vh, 64px)' },
      panelClass: 'search-dialog-panel',
      autoFocus: false,
    });
  }

  dismissAlarmBanner(alarmId: string): void {
    this.dismissedAlarmIds.update((prev) => {
      const next = new Set(prev);
      next.add(alarmId);
      return next;
    });
  }

  onLogout(): void {
    this.authService.logout();
  }

  private refreshNavCounts(appIds: readonly string[], env: number | null): void {
    const hasToken =
      typeof this.authService.token === 'function' ? Boolean(this.authService.token()) : true;
    if (!hasToken || !this.authService.isAuthenticated()) {
      return;
    }

    this.navIssuesSub?.unsubscribe();
    this.navIssuesSub =
      this.issueService
        ?.searchIssues?.({
          applicationIds: appIds,
          environment: env,
          status: 0,
          page: 1,
          pageSize: 1,
        })
        ?.pipe(
          catchError(() => of(null)),
          takeUntilDestroyed(this.destroyRef),
        )
        ?.subscribe((res) => {
          if (res) {
            this.openIssueCount.set(res.totalCount);
          }
        }) ?? null;

    this.navAlarmsSub?.unsubscribe();
    this.navAlarmsSub =
      this.alarmService
        ?.searchIncidents?.({
          applicationIds: appIds,
          status: 0,
          page: 1,
          pageSize: 1,
        })
        ?.pipe(
          catchError(() => of(null)),
          takeUntilDestroyed(this.destroyRef),
        )
        ?.subscribe((res) => {
          if (res) {
            this.activeIncidentCount.set(res.totalCount);
          }
        }) ?? null;
  }

  private remountActiveView(): void {
    if (this.remountTimerId !== null) {
      clearTimeout(this.remountTimerId);
    }
    this.isRemountingOutlet.set(true);
    this.remountTimerId = setTimeout(() => {
      this.remountTimerId = null;
      this.isRemountingOutlet.set(false);
    }, 0);
  }
}
