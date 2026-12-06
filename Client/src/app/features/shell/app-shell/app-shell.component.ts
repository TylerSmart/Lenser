import { Component, DestroyRef, computed, inject, signal } from '@angular/core';
import { MatButtonModule } from '@angular/material/button';
import { MatDialog } from '@angular/material/dialog';
import { MatDividerModule } from '@angular/material/divider';
import { MatFormFieldModule } from '@angular/material/form-field';
import { MatIconModule } from '@angular/material/icon';
import { MatMenuModule } from '@angular/material/menu';
import { MatSelectChange, MatSelectModule } from '@angular/material/select';
import { MatTooltipModule } from '@angular/material/tooltip';
import { takeUntilDestroyed, toSignal } from '@angular/core/rxjs-interop';
import {
  ActivatedRouteSnapshot,
  NavigationEnd,
  Router,
  RouterLink,
  RouterLinkActive,
  RouterOutlet,
} from '@angular/router';
import { filter, map, startWith } from 'rxjs';
import { APP_BRAND_ICON, APP_BRAND_MARK_SRC, APP_NAME } from '../../../app.branding';
import { TimeGranularityPreset, TimeRangePreset } from '../../../core/models/observability.models';
import { AccountService } from '../../../core/services/account/account.service';
import { AuthService } from '../../../core/services/auth/auth.service';
import { LiveTailService } from '../../../core/services/live-tail/live-tail.service';
import { ObservabilityContextService } from '../../../core/services/observability-context/observability-context.service';
import { PwaService } from '../../../core/services/pwa/pwa.service';
import { ThemeMode, ThemeService } from '../../../core/services/theme/theme.service';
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

const TIME_RANGES: readonly TimeRangePreset[] = ['15m', '1h', '6h', '24h', '7d', '30d', '90d'];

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
    MatButtonModule,
    MatFormFieldModule,
    MatIconModule,
    MatMenuModule,
    MatSelectModule,
    MatTooltipModule,
    MatDividerModule,
  ],
  selector: 'app-shell',
  templateUrl: './app-shell.component.html',
  styleUrl: './app-shell.component.scss',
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
  private readonly dialog = inject(MatDialog);
  private readonly router = inject(Router);
  private readonly destroyRef = inject(DestroyRef);

  protected readonly isRemountingOutlet = signal<boolean>(false);
  protected readonly dismissedAlarmIds = signal<ReadonlySet<string>>(new Set());
  private remountTimerId: ReturnType<typeof setTimeout> | null = null;

  protected readonly activeAlarmBanner = computed(() => {
    const dismissed = this.dismissedAlarmIds();
    return this.liveTailService.latestAlarms().find((a) => !dismissed.has(a.id)) ?? null;
  });

  private readonly handleKeyDown = (event: KeyboardEvent): void => {
    if ((event.ctrlKey || event.metaKey) && event.key.toLowerCase() === 'k') {
      event.preventDefault();
      this.openGlobalSearch();
    }
  };

  constructor() {
    this.contextService.loadApplications();

    if (typeof navigator === 'undefined' || navigator.onLine !== false) {
      void this.liveTailService.connect();
    }

    if (typeof window !== 'undefined') {
      window.addEventListener('keydown', this.handleKeyDown);
    }

    this.authService.backendRecovered$
      ?.pipe(takeUntilDestroyed(this.destroyRef))
      .subscribe((bootedWhileOffline) => {
        if (bootedWhileOffline && this.dialog.openDialogs.length === 0) {
          this.remountActiveView();
        }
      });

    this.destroyRef.onDestroy(() => {
      if (typeof window !== 'undefined') {
        window.removeEventListener('keydown', this.handleKeyDown);
      }
      if (this.remountTimerId !== null) {
        clearTimeout(this.remountTimerId);
        this.remountTimerId = null;
      }
    });
  }

  /** Routes opt out of the centered max-width layout with `data: { fullWidth: true }`. */
  protected readonly isFullWidthRoute = toSignal(
    this.router.events.pipe(
      filter((event) => event instanceof NavigationEnd),
      startWith(null),
      map(() => hasFullWidthData(this.router.routerState.snapshot.root)),
    ),
    { initialValue: false },
  );

  protected readonly themeIcon = computed(() => THEME_ICONS[this.themeService.mode()]);
  protected readonly themeLabel = computed(() => THEME_LABELS[this.themeService.mode()]);

  protected readonly selectedAppSelectValues = computed<string[]>(() => {
    const ids = this.contextService.selectedApplicationIds();
    return ids.length === 0 ? [this.allAppsSentinel] : [...ids];
  });

  protected readonly selectedAppsTriggerLabel = computed<string>(() => {
    const ids = this.contextService.selectedApplicationIds();
    if (ids.length === 0) {
      return 'All Applications';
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
    const wasAll = this.contextService.selectedApplicationIds().length === 0;
    const hasSentinel = rawValues.includes(this.allAppsSentinel);
    const realIds = rawValues.filter((v) => v && v !== this.allAppsSentinel);

    if ((!wasAll && hasSentinel) || realIds.length === 0) {
      this.contextService.setApplications([]);
      event.source.value = [this.allAppsSentinel];
      if (!wasAll && hasSentinel) {
        event.source.close();
      }
      return;
    }

    this.contextService.setApplications(realIds);
    event.source.value = realIds;
  }

  onTimeRangeSelectionChange(range: TimeRangePreset): void {
    this.contextService.setTimeRange(range);
  }

  onGranularitySelectionChange(granularity: TimeGranularityPreset): void {
    this.contextService.setGranularity(granularity);
  }

  openGlobalSearch(): void {
    if (
      this.dialog.openDialogs.some(
        (d) => d.componentInstance instanceof GlobalSearchDialogComponent,
      )
    ) {
      return;
    }
    this.dialog.open(GlobalSearchDialogComponent, { width: '560px' });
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
