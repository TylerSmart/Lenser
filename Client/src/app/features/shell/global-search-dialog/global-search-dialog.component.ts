import { A11yModule } from '@angular/cdk/a11y';
import {
  Component,
  DestroyRef,
  ElementRef,
  afterNextRender,
  computed,
  inject,
  signal,
  viewChild,
} from '@angular/core';
import { MatButtonModule } from '@angular/material/button';
import { MatDialogRef } from '@angular/material/dialog';
import { MatDividerModule } from '@angular/material/divider';
import { MatFormFieldModule } from '@angular/material/form-field';
import { MatIconModule } from '@angular/material/icon';
import { MatInputModule } from '@angular/material/input';
import { MatListModule } from '@angular/material/list';
import { MatProgressSpinnerModule } from '@angular/material/progress-spinner';
import { Router } from '@angular/router';
import { GlobalSearchHitDto } from '../../../core/models/observability.models';
import { TelemetryService } from '../../../core/services/telemetry/telemetry.service';

export interface SearchQuickAction {
  readonly id: string;
  readonly kind: 'Navigate';
  readonly title: string;
  readonly subtitle: string;
  readonly icon: string;
  readonly route: string;
}

type SearchSectionLabel = 'Quick Actions' | 'Telemetry Results';

type SearchPaletteEntry =
  | {
      readonly entryKind: 'action';
      readonly section: SearchSectionLabel;
      readonly item: SearchQuickAction;
    }
  | {
      readonly entryKind: 'hit';
      readonly section: SearchSectionLabel;
      readonly item: GlobalSearchHitDto;
    };

function getIconForHitKind(kind: string): string {
  const normalized = kind.toLowerCase();
  if (normalized.includes('trace')) {
    return 'account_tree';
  }
  if (normalized.includes('issue') || normalized.includes('exception')) {
    return 'bug_report';
  }
  if (normalized.includes('host') || normalized.includes('node')) {
    return 'dns';
  }
  if (normalized.includes('alarm') || normalized.includes('alert')) {
    return 'notifications_active';
  }
  if (normalized.includes('app')) {
    return 'apps';
  }
  return 'manage_search';
}

@Component({
  imports: [
    A11yModule,
    MatButtonModule,
    MatDividerModule,
    MatFormFieldModule,
    MatIconModule,
    MatInputModule,
    MatListModule,
    MatProgressSpinnerModule,
  ],
  selector: 'app-global-search-dialog',
  templateUrl: './global-search-dialog.component.html',
  styleUrl: './global-search-dialog.component.scss',
  host: {
    '(keydown.arrowdown)': 'onArrowDown($event)',
    '(keydown.arrowup)': 'onArrowUp($event)',
    '(keydown.enter)': 'onEnter($event)',
  },
})
export class GlobalSearchDialogComponent {
  private readonly hostRef = inject(ElementRef<HTMLElement>);
  private readonly telemetryService = inject(TelemetryService);
  private readonly router = inject(Router);
  private readonly destroyRef = inject(DestroyRef);
  protected readonly dialogRef = inject(MatDialogRef<GlobalSearchDialogComponent>);

  private readonly searchInputRef = viewChild<ElementRef<HTMLInputElement>>('searchInput');

  protected readonly query = signal('');
  protected readonly isSearching = signal(false);
  protected readonly activeIndex = signal(0);
  protected readonly hits = signal<readonly GlobalSearchHitDto[]>([]);

  protected readonly quickActions: readonly SearchQuickAction[] = [
    {
      id: 'nav-dashboard',
      kind: 'Navigate',
      title: 'Overview',
      subtitle: 'Telemetry summary, throughput, and error rate',
      icon: 'monitoring',
      route: '/dashboard',
    },
    {
      id: 'nav-issues',
      kind: 'Navigate',
      title: 'Issues',
      subtitle: 'Exception groups and regressions',
      icon: 'bug_report',
      route: '/issues',
    },
    {
      id: 'nav-explorer',
      kind: 'Navigate',
      title: 'Request Explorer',
      subtitle: 'HTTP requests, slow endpoints, and logs',
      icon: 'manage_search',
      route: '/explorer',
    },
    {
      id: 'nav-traces',
      kind: 'Navigate',
      title: 'Distributed Traces',
      subtitle: 'Service waterfall spans and dependencies',
      icon: 'account_tree',
      route: '/traces',
    },
    {
      id: 'nav-hosts',
      kind: 'Navigate',
      title: 'Hosts & Hardware',
      subtitle: 'CPU, RAM, GPU utilization, and node telemetry',
      icon: 'dns',
      route: '/hosts',
    },
    {
      id: 'nav-live-tail',
      kind: 'Navigate',
      title: 'Live Tail',
      subtitle: 'Real-time streaming telemetry events',
      icon: 'sensors',
      route: '/live-tail',
    },
    {
      id: 'nav-security',
      kind: 'Navigate',
      title: 'Security Radar',
      subtitle: 'Exploit probe detection and suspicious traffic',
      icon: 'shield',
      route: '/security',
    },
    {
      id: 'nav-alarms',
      kind: 'Navigate',
      title: 'Alarms & Channels',
      subtitle: 'Alert rules, active incidents, and notification sinks',
      icon: 'notifications_active',
      route: '/alarms',
    },
  ];

  protected readonly paletteEntries = computed<readonly SearchPaletteEntry[]>(() => {
    const trimmed = this.query().trim().toLowerCase();
    const matchedActions = trimmed
      ? this.quickActions.filter(
          (a) =>
            a.title.toLowerCase().includes(trimmed) || a.subtitle.toLowerCase().includes(trimmed),
        )
      : this.quickActions;

    const entries: SearchPaletteEntry[] = matchedActions.map((item) => ({
      entryKind: 'action' as const,
      section: 'Quick Actions' as const,
      item,
    }));

    if (trimmed) {
      for (const hit of this.hits()) {
        entries.push({
          entryKind: 'hit' as const,
          section: 'Telemetry Results' as const,
          item: hit,
        });
      }
    }
    return entries;
  });

  private debounceTimer: ReturnType<typeof setTimeout> | null = null;

  constructor() {
    afterNextRender(() => {
      this.searchInputRef()?.nativeElement.focus();
    });

    this.destroyRef.onDestroy(() => {
      if (this.debounceTimer !== null) {
        clearTimeout(this.debounceTimer);
        this.debounceTimer = null;
      }
    });
  }

  onQueryInput(event: Event): void {
    const val = (event.target as HTMLInputElement).value;
    this.query.set(val);
    this.activeIndex.set(0);

    if (this.debounceTimer !== null) {
      clearTimeout(this.debounceTimer);
      this.debounceTimer = null;
    }

    const trimmed = val.trim();
    if (!trimmed) {
      this.hits.set([]);
      this.isSearching.set(false);
      return;
    }

    this.debounceTimer = setTimeout(() => {
      this.debounceTimer = null;
      this.executeSearch(trimmed);
    }, 150);
  }

  executeSearch(q = this.query().trim()): void {
    const trimmed = q.trim();
    if (!trimmed) {
      return;
    }
    if (this.query().trim() !== trimmed) {
      this.query.set(q);
    }
    this.isSearching.set(true);
    this.telemetryService.globalSearch(trimmed, 20).subscribe({
      next: (res) => {
        this.hits.set(res.hits);
        this.activeIndex.set(0);
        this.isSearching.set(false);
      },
      error: () => {
        this.isSearching.set(false);
      },
    });
  }

  onArrowDown(event: Event): void {
    event.preventDefault();
    const count = this.paletteEntries().length;
    if (count > 0) {
      this.activeIndex.update((i) => (i + 1) % count);
      this.scrollActiveIntoView();
    }
  }

  onArrowUp(event: Event): void {
    event.preventDefault();
    const count = this.paletteEntries().length;
    if (count > 0) {
      this.activeIndex.update((i) => (i - 1 + count) % count);
      this.scrollActiveIntoView();
    }
  }

  private scrollActiveIntoView(): void {
    setTimeout(() => {
      const activeEl = this.hostRef.nativeElement.querySelector(
        '.result-item.active',
      ) as HTMLElement | null;
      if (typeof activeEl?.scrollIntoView === 'function') {
        activeEl.scrollIntoView({ block: 'nearest' });
      }
    });
  }

  onEnter(event: Event): void {
    const target = event.target as HTMLElement | null;
    if (target?.tagName === 'BUTTON') {
      return;
    }
    const entries = this.paletteEntries();
    const idx = this.activeIndex();
    if (idx >= 0 && idx < entries.length) {
      event.preventDefault();
      void this.navigateToRoute(entries[idx].item.route);
    } else if (this.query().trim()) {
      event.preventDefault();
      this.executeSearch();
    }
  }

  openAction(action: SearchQuickAction): void {
    void this.navigateToRoute(action.route);
  }

  openHit(hit: GlobalSearchHitDto): void {
    void this.navigateToRoute(hit.route);
  }

  clearQuery(): void {
    if (this.debounceTimer !== null) {
      clearTimeout(this.debounceTimer);
      this.debounceTimer = null;
    }
    this.query.set('');
    this.hits.set([]);
    this.activeIndex.set(0);
    this.isSearching.set(false);
    this.searchInputRef()?.nativeElement.focus();
  }

  protected getHitIcon(kind: string): string {
    return getIconForHitKind(kind);
  }

  protected getHitBadgeClass(kind: string): string {
    const normalized = kind.toLowerCase();
    if (normalized.includes('issue') || normalized.includes('exception')) {
      return 'type-issue';
    }
    if (normalized.includes('host') || normalized.includes('node')) {
      return 'type-host';
    }
    return 'type-trace';
  }

  private async navigateToRoute(route: string): Promise<void> {
    this.dialogRef.close();
    await this.router.navigateByUrl(route);
  }
}
