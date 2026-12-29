import { signal } from '@angular/core';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import { MatDialog } from '@angular/material/dialog';
import { MatSelectChange } from '@angular/material/select';
import { provideRouter } from '@angular/router';
import { Subject, of } from 'rxjs';
import { APP_BRAND_ICON, APP_BRAND_MARK_SRC, APP_NAME } from '../../../app.branding';
import { LiveDashboardRefreshSignalDto } from '../../../core/models/observability.models';
import { AccountService } from '../../../core/services/account/account.service';
import { AlarmService } from '../../../core/services/alarm/alarm.service';
import { AuthService } from '../../../core/services/auth/auth.service';
import { IssueService } from '../../../core/services/issue/issue.service';
import { LiveTailService } from '../../../core/services/live-tail/live-tail.service';
import { NotificationService } from '../../../core/services/notification/notification.service';
import { ObservabilityContextService } from '../../../core/services/observability-context/observability-context.service';
import { PwaService } from '../../../core/services/pwa/pwa.service';
import { ThemeService } from '../../../core/services/theme/theme.service';
import { GlobalSearchDialogComponent } from '../global-search-dialog/global-search-dialog.component';
import { AppShellComponent } from './app-shell.component';

describe('AppShellComponent', () => {
  let component: AppShellComponent;
  let fixture: ComponentFixture<AppShellComponent>;
  let mockDialog: { open: ReturnType<typeof vi.fn>; openDialogs: unknown[] };

  const mockIsBackendUnreachable = signal<boolean>(false);
  const mockIsRetryingConnection = signal<boolean>(false);
  const mockBackendRecovered$ = new Subject<boolean>();
  const mockAuthService = {
    currentUser: () => ({ id: '1', username: 'alice', email: 'alice@example.com' }),
    isAuthenticated: () => true,
    isBackendUnreachable: mockIsBackendUnreachable.asReadonly(),
    isRetryingConnection: mockIsRetryingConnection.asReadonly(),
    backendRecovered$: mockBackendRecovered$,
    retryConnectionNow: vi.fn(),
    logout: vi.fn(),
  };

  const mockAccountService = {
    openAccountSettingsDialog: vi.fn(),
  };

  const mockThemeService = {
    mode: () => 'light',
    setMode: vi.fn(),
    openThemeSettingsDialog: vi.fn(),
  };

  const mockApplications = signal<{ id: string; name: string }[]>([]);
  const mockSelectedIds = signal<readonly string[]>([]);
  const mockSelectedGranularity = signal('auto');
  const mockAvailableGranularities = signal([
    { value: 'auto', label: 'Auto (1h)' },
    { value: '5m', label: 'Every 5m' },
  ]);
  const mockContextService = {
    applications: mockApplications,
    selectedApplicationIds: mockSelectedIds,
    selectedApplicationId: signal<string | null>(null),
    selectedTimeRange: signal('24h'),
    selectedGranularity: mockSelectedGranularity,
    availableGranularities: mockAvailableGranularities,
    loadApplications: vi.fn(),
    setApplication: vi.fn(),
    setApplications: vi.fn((ids: readonly string[]) => mockSelectedIds.set(ids)),
    setTimeRange: vi.fn(),
    setGranularity: vi.fn((g: string) => mockSelectedGranularity.set(g)),
  };

  const mockDashboardRefresh$ = new Subject<LiveDashboardRefreshSignalDto>();
  const mockLiveTailService = {
    latestAlarms: signal([]),
    dashboardRefresh$: mockDashboardRefresh$,
    connect: vi.fn().mockResolvedValue(undefined),
  };

  const mockUnreadCount = signal<number>(0);
  const mockNotificationService = {
    unreadCount: mockUnreadCount.asReadonly(),
    refreshUnreadCountSafe: vi.fn(),
    syncBrowserTimeZoneSafe: vi.fn(),
    getFeed: vi.fn(() => of({ unreadCount: mockUnreadCount(), items: [] })),
    markAllRead: vi.fn(() => of(undefined)),
    markRead: vi.fn(() => of(undefined)),
  };

  const mockIssueService = {
    searchIssues: vi.fn(() => of({ items: [], totalCount: 3, page: 1, pageSize: 1 })),
  };

  const mockAlarmService = {
    searchIncidents: vi.fn(() => of({ items: [], totalCount: 2, page: 1, pageSize: 1 })),
  };

  const mockCanShowInstallOption = signal<boolean>(false);
  const mockUpdateAvailable = signal<boolean>(false);
  const mockIsApplyingUpdate = signal<boolean>(false);
  const mockCanCheckForUpdate = signal<boolean>(false);
  const mockIsCheckingForUpdate = signal<boolean>(false);
  const mockPwaService = {
    canShowInstallOption: mockCanShowInstallOption.asReadonly(),
    updateAvailable: mockUpdateAvailable.asReadonly(),
    isApplyingUpdate: mockIsApplyingUpdate.asReadonly(),
    canCheckForUpdate: mockCanCheckForUpdate.asReadonly(),
    isCheckingForUpdate: mockIsCheckingForUpdate.asReadonly(),
    promptInstall: vi.fn(),
    applyUpdate: vi.fn(),
    checkForUpdateManually: vi.fn(),
  };

  beforeEach(async () => {
    mockIsBackendUnreachable.set(false);
    mockIsRetryingConnection.set(false);
    mockCanShowInstallOption.set(false);
    mockUpdateAvailable.set(false);
    mockIsApplyingUpdate.set(false);
    mockCanCheckForUpdate.set(false);
    mockIsCheckingForUpdate.set(false);
    mockAuthService.retryConnectionNow.mockClear();
    mockPwaService.promptInstall.mockClear();
    mockPwaService.applyUpdate.mockClear();
    mockPwaService.checkForUpdateManually.mockClear();
    mockContextService.loadApplications.mockClear();
    mockContextService.setApplications.mockClear();
    mockApplications.set([]);
    mockSelectedIds.set([]);
    mockSelectedGranularity.set('auto');
    mockIssueService.searchIssues.mockClear();
    mockAlarmService.searchIncidents.mockClear();
    mockDialog = {
      open: vi.fn(),
      openDialogs: [],
    };

    await TestBed.configureTestingModule({
      imports: [AppShellComponent],
      providers: [
        provideRouter([]),
        { provide: AuthService, useValue: mockAuthService },
        { provide: AccountService, useValue: mockAccountService },
        { provide: NotificationService, useValue: mockNotificationService },
        { provide: ObservabilityContextService, useValue: mockContextService },
        { provide: LiveTailService, useValue: mockLiveTailService },
        { provide: IssueService, useValue: mockIssueService },
        { provide: AlarmService, useValue: mockAlarmService },
        { provide: ThemeService, useValue: mockThemeService },
        { provide: PwaService, useValue: mockPwaService },
        { provide: MatDialog, useValue: mockDialog },
      ],
    }).compileComponents();

    fixture = TestBed.createComponent(AppShellComponent);
    component = fixture.componentInstance;
    fixture.detectChanges();
  });

  it('renders branding and observability navigation links', () => {
    expect(component).toBeTruthy();
    expect(mockContextService.loadApplications).toHaveBeenCalled();

    const text = fixture.nativeElement.textContent;
    expect(text).toContain(APP_NAME);
    expect(text).toContain('Overview');
    expect(text).toContain('Issues');
    expect(text).toContain('Explorer');
    expect(text).toContain('Traces');
    expect(text).toContain('Hosts');
    expect(text).toContain('Monitors');
    expect(text).toContain('Live Tail');
    expect(text).toContain('Security');
    expect(text).toContain('Alarms');
    expect(text).toContain('Applications');
    expect(text).toContain('Settings');

    if (APP_BRAND_MARK_SRC) {
      const brandImg = fixture.nativeElement.querySelector(
        '.brand-badge img.brand-icon',
      ) as HTMLImageElement | null;
      expect(brandImg?.getAttribute('src')).toBe(APP_BRAND_MARK_SRC);
    } else {
      const brandIcon = fixture.nativeElement.querySelector('.brand-badge mat-icon');
      expect(brandIcon?.textContent?.trim()).toBe(APP_BRAND_ICON);
    }
  });

  it('calls authService.logout on onLogout', () => {
    component.onLogout();
    expect(mockAuthService.logout).toHaveBeenCalled();
  });

  it('shows reconnection banner when backend is unreachable and retries on button click', () => {
    expect(fixture.nativeElement.querySelector('[data-testid="connection-banner"]')).toBeNull();

    mockIsBackendUnreachable.set(true);
    fixture.detectChanges();

    const banner = fixture.nativeElement.querySelector('[data-testid="connection-banner"]');
    expect(banner).toBeTruthy();
    expect(banner.textContent).toContain("you're still signed in");

    const retryBtn = banner.querySelector('button') as HTMLButtonElement;
    retryBtn.click();
    expect(mockAuthService.retryConnectionNow).toHaveBeenCalledTimes(1);
  });

  it('renders account menu trigger as a mat-icon-button matching the theme switcher', () => {
    const accountBtn = fixture.nativeElement.querySelector(
      'button.user-profile-btn',
    ) as HTMLButtonElement | null;
    expect(accountBtn).toBeTruthy();
    expect(accountBtn?.hasAttribute('mat-icon-button')).toBe(true);
    expect(accountBtn?.querySelector('mat-icon')?.textContent?.trim()).toBe('account_circle');
    expect(accountBtn?.querySelector('.user-name')?.textContent?.trim()).toBe('alice');
  });

  it('shows Install and Update actions in user menu when PWA service exposes them', () => {
    mockCanShowInstallOption.set(true);
    mockUpdateAvailable.set(true);
    fixture.detectChanges();

    const userMenuBtn = fixture.nativeElement.querySelector(
      'button.user-profile-btn',
    ) as HTMLButtonElement;
    userMenuBtn.click();
    fixture.detectChanges();

    const installBtn = document.querySelector(
      '[data-testid="pwa-install-menu-item"]',
    ) as HTMLButtonElement | null;
    const updateBtn = document.querySelector(
      '[data-testid="pwa-update-menu-item"]',
    ) as HTMLButtonElement | null;

    expect(installBtn?.textContent).toContain(`Install ${APP_NAME}`);
    expect(updateBtn?.textContent).toContain('Update App');

    installBtn?.click();
    expect(mockPwaService.promptInstall).toHaveBeenCalledTimes(1);

    userMenuBtn.click();
    fixture.detectChanges();
    const updateBtnAgain = document.querySelector(
      '[data-testid="pwa-update-menu-item"]',
    ) as HTMLButtonElement | null;
    updateBtnAgain?.click();
    expect(mockPwaService.applyUpdate).toHaveBeenCalledTimes(1);
  });

  it('shows Check for Updates in user menu when installed without an update and swaps to Update App when ready', () => {
    mockCanCheckForUpdate.set(true);
    mockUpdateAvailable.set(false);
    fixture.detectChanges();

    const userMenuBtn = fixture.nativeElement.querySelector(
      'button.user-profile-btn',
    ) as HTMLButtonElement;
    userMenuBtn.click();
    fixture.detectChanges();

    const checkBtn = document.querySelector(
      '[data-testid="pwa-check-update-menu-item"]',
    ) as HTMLButtonElement | null;
    expect(checkBtn).toBeTruthy();
    expect(checkBtn?.disabled).toBe(false);
    expect(checkBtn?.textContent).toContain('Check for Updates');
    expect(document.querySelector('[data-testid="pwa-update-menu-item"]')).toBeNull();

    checkBtn?.click();
    expect(mockPwaService.checkForUpdateManually).toHaveBeenCalledTimes(1);

    mockIsCheckingForUpdate.set(true);
    fixture.detectChanges();
    userMenuBtn.click();
    fixture.detectChanges();

    const checkingBtn = document.querySelector(
      '[data-testid="pwa-check-update-menu-item"]',
    ) as HTMLButtonElement | null;
    expect(checkingBtn?.disabled).toBe(true);
    expect(checkingBtn?.textContent).toContain('Checking for Updates...');

    (document.querySelector('.cdk-overlay-backdrop') as HTMLElement | null)?.click();
    fixture.detectChanges();

    mockUpdateAvailable.set(true);
    fixture.detectChanges();
    userMenuBtn.click();
    fixture.detectChanges();

    expect(document.querySelector('[data-testid="pwa-check-update-menu-item"]')).toBeNull();
    expect(document.querySelector('[data-testid="pwa-update-menu-item"]')).toBeTruthy();
  });

  it('renders accessible main navigation pills and a mobile overflow menu trigger', () => {
    const navLinks = fixture.nativeElement.querySelectorAll(
      'nav[aria-label="Main Navigation"] a.nav-link',
    ) as NodeListOf<HTMLAnchorElement>;
    expect(navLinks.length).toBe(11);
    for (const link of Array.from(navLinks)) {
      expect(link.getAttribute('aria-label')).toBeTruthy();
    }

    const mobileMoreBtn = fixture.nativeElement.querySelector('button.mobile-more-btn');
    expect(mobileMoreBtn).toBeTruthy();
  });

  it('toggles multi-select application filter with All Applications sentinel and updates trigger label', () => {
    mockApplications.set([
      { id: 'app-1', name: 'Alpha' },
      { id: 'app-2', name: 'Beta' },
      { id: 'app-3', name: 'Gamma' },
    ]);
    fixture.detectChanges();

    const triggerText = () =>
      fixture.nativeElement.querySelector('#shell-app-select .mat-mdc-select-value')?.textContent;
    expect(triggerText()).toContain('All Applications');

    const closeSpy = vi.fn();
    const fakeSource = {
      value: [] as string[],
      close: closeSpy,
    } as unknown as MatSelectChange['source'];

    // Deselecting Gamma while All Applications was active keeps Alpha + Beta checked and unchecks __ALL__
    component.onAppSelectionChange(new MatSelectChange(fakeSource, ['__ALL__', 'app-1', 'app-2']));
    fixture.detectChanges();
    expect(mockSelectedIds()).toEqual(['app-1', 'app-2']);
    expect(fakeSource.value).toEqual(['app-1', 'app-2']);
    expect(triggerText()).toContain('Alpha, Beta');
    expect(closeSpy).not.toHaveBeenCalled();

    // Clicking All Applications while partial checks ALL checkboxes and resets selectedApplicationIds to []
    component.onAppSelectionChange(new MatSelectChange(fakeSource, ['__ALL__', 'app-1', 'app-2']));
    fixture.detectChanges();
    expect(mockSelectedIds()).toEqual([]);
    expect(fakeSource.value).toEqual(['__ALL__', 'app-1', 'app-2', 'app-3']);
    expect(triggerText()).toContain('All Applications');

    // Clicking All Applications while all are checked unchecks ALL checkboxes
    component.onAppSelectionChange(new MatSelectChange(fakeSource, ['app-1', 'app-2', 'app-3']));
    fixture.detectChanges();
    expect(mockSelectedIds()).toEqual([]);
    expect(fakeSource.value).toEqual([]);
    expect(triggerText()).toContain('Select applications…');

    // Selecting Alpha from the cleared state checks only Alpha
    component.onAppSelectionChange(new MatSelectChange(fakeSource, ['app-1']));
    fixture.detectChanges();
    expect(mockSelectedIds()).toEqual(['app-1']);
    expect(fakeSource.value).toEqual(['app-1']);
    expect(triggerText()).toContain('Alpha');

    // Checking all individual apps promotes to All Applications (checks __ALL__ too)
    component.onAppSelectionChange(new MatSelectChange(fakeSource, ['app-1', 'app-2', 'app-3']));
    fixture.detectChanges();
    expect(mockSelectedIds()).toEqual([]);
    expect(fakeSource.value).toEqual(['__ALL__', 'app-1', 'app-2', 'app-3']);
    expect(triggerText()).toContain('All Applications');

    // Unchecking All Applications then closing panel restores All Applications
    component.onAppSelectionChange(new MatSelectChange(fakeSource, ['app-1', 'app-2', 'app-3']));
    fixture.detectChanges();
    expect(triggerText()).toContain('Select applications…');
    component.onAppSelectOpenedChange(false);
    fixture.detectChanges();
    expect(mockSelectedIds()).toEqual([]);
    expect(triggerText()).toContain('All Applications');
  });

  it('renders and updates global granularity selector', async () => {
    await fixture.whenStable();
    fixture.detectChanges();

    const granularitySelect = fixture.nativeElement.querySelector('#shell-granularity-select');
    expect(granularitySelect).toBeTruthy();
    expect(granularitySelect.textContent).toContain('Auto (1h)');

    component.onGranularitySelectionChange('5m');
    fixture.detectChanges();
    await fixture.whenStable();
    fixture.detectChanges();
    expect(mockContextService.setGranularity).toHaveBeenCalledWith('5m');
    expect(granularitySelect.textContent).toContain('Every 5m');
  });

  it('renders global search as a single circular icon button and toggles it on repeat open calls', () => {
    const searchBtns = fixture.nativeElement.querySelectorAll('[data-testid="global-search-btn"]');
    expect(searchBtns.length).toBe(1);
    expect((searchBtns[0] as HTMLElement).hasAttribute('mat-icon-button')).toBe(true);

    const mockClose = vi.fn();
    mockDialog.open.mockReturnValue({ close: mockClose });

    component.openGlobalSearch();
    expect(mockDialog.open).toHaveBeenCalledTimes(1);
    const config = mockDialog.open.mock.calls[0]?.[1];
    expect(config?.width).toBe('620px');
    expect(config?.autoFocus).toBe(false);

    mockDialog.openDialogs.push({
      componentInstance: Object.create(GlobalSearchDialogComponent.prototype),
      close: mockClose,
    });

    component.openGlobalSearch();
    expect(mockDialog.open).toHaveBeenCalledTimes(1);
    expect(mockClose).toHaveBeenCalledTimes(1);
  });

  it('renders open issue and active alarm counts inside matBadge elements', async () => {
    await fixture.whenStable();
    fixture.detectChanges();

    const issuesBadge = fixture.nativeElement.querySelector('[data-testid="nav-issues-count"]');
    const alarmsBadge = fixture.nativeElement.querySelector('[data-testid="nav-alarms-count"]');

    expect(issuesBadge).toBeTruthy();
    expect(alarmsBadge).toBeTruthy();
    expect(issuesBadge.textContent?.trim()).toBe('3');
    expect(alarmsBadge.textContent?.trim()).toBe('2');
  });

  it('refreshes nav badge counts only when dashboardRefresh$ signals affectsBadgeCounts and coalesces bursts', async () => {
    vi.useFakeTimers();
    try {
      fixture.destroy();
      fixture = TestBed.createComponent(AppShellComponent);
      fixture.detectChanges();

      // Clear initial load calls from constructor effect
      mockIssueService.searchIssues.mockClear();
      mockAlarmService.searchIncidents.mockClear();

      // Generic request/metric ingest signals must NOT poll issues/alarms
      mockDashboardRefresh$.next({
        applicationId: 'app-1',
        timestamp: '2026-12-29T00:00:00Z',
      });
      mockDashboardRefresh$.next({
        applicationId: 'app-1',
        timestamp: '2026-12-29T00:00:01Z',
        affectsBadgeCounts: false,
      });
      await vi.advanceTimersByTimeAsync(2000);
      expect(mockIssueService.searchIssues).not.toHaveBeenCalled();
      expect(mockAlarmService.searchIncidents).not.toHaveBeenCalled();

      // When scoped to app-1, affectsBadgeCounts signal for app-2 is ignored
      mockSelectedIds.set(['app-1']);
      fixture.detectChanges();
      mockIssueService.searchIssues.mockClear();
      mockAlarmService.searchIncidents.mockClear();

      mockDashboardRefresh$.next({
        applicationId: 'app-2',
        timestamp: '2026-12-29T00:00:02Z',
        affectsBadgeCounts: true,
      });
      await vi.advanceTimersByTimeAsync(2000);
      expect(mockIssueService.searchIssues).not.toHaveBeenCalled();
      expect(mockAlarmService.searchIncidents).not.toHaveBeenCalled();

      // Multiple matching badge signals within 1500ms coalesce into one refresh
      mockDashboardRefresh$.next({
        applicationId: 'app-1',
        timestamp: '2026-12-29T00:00:03Z',
        affectsBadgeCounts: true,
      });
      mockDashboardRefresh$.next({
        applicationId: null,
        timestamp: '2026-12-29T00:00:03.500Z',
        affectsBadgeCounts: true,
      });
      await vi.advanceTimersByTimeAsync(1600);
      expect(mockIssueService.searchIssues).toHaveBeenCalledTimes(1);
      expect(mockAlarmService.searchIncidents).toHaveBeenCalledTimes(1);
    } finally {
      vi.useRealTimers();
    }
  });
});
