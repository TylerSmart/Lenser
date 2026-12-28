import { DatePipe } from '@angular/common';
import { Component, OnInit, computed, inject, signal } from '@angular/core';
import { MatButtonModule } from '@angular/material/button';
import { MatCardModule } from '@angular/material/card';
import { MatCheckboxModule } from '@angular/material/checkbox';
import { MatFormFieldModule } from '@angular/material/form-field';
import { MatIconModule } from '@angular/material/icon';
import { MatInputModule } from '@angular/material/input';
import { MatSelectModule } from '@angular/material/select';
import { RouterLink } from '@angular/router';
import { formatLiveEventKindLabel } from '../../../core/models/observability.models';
import { LiveTailService } from '../../../core/services/live-tail/live-tail.service';
import { ObservabilityContextService } from '../../../core/services/observability-context/observability-context.service';

@Component({
  imports: [
    DatePipe,
    RouterLink,
    MatButtonModule,
    MatCardModule,
    MatCheckboxModule,
    MatFormFieldModule,
    MatIconModule,
    MatInputModule,
    MatSelectModule,
  ],
  selector: 'app-live-tail-page',
  templateUrl: './live-tail-page.component.html',
  styleUrl: './live-tail-page.component.scss',
})
export class LiveTailPageComponent implements OnInit {
  protected readonly liveTailService = inject(LiveTailService);
  private readonly contextService = inject(ObservabilityContextService);

  protected readonly formatKind = formatLiveEventKindLabel;
  protected readonly kindFilter = signal<number | null>(null);
  protected readonly includeHostMetrics = signal(false);
  protected readonly searchTerm = signal('');

  protected readonly filteredEvents = computed(() => {
    const appIds = this.contextService.selectedApplicationIds();
    const kind = this.kindFilter();
    const showMetrics = this.includeHostMetrics() || kind === 3;
    const term = this.searchTerm().trim().toLowerCase();

    return this.liveTailService.events().filter((evt) => {
      if (appIds.length > 0 && (!evt.applicationId || !appIds.includes(evt.applicationId))) {
        return false;
      }
      const isHostMetric = Number(evt.kind) === 3 || evt.kind === 'HostMetric';
      if (!showMetrics && isHostMetric) {
        return false;
      }
      if (kind !== null && Number(evt.kind) !== kind && evt.kind !== this.kindName(kind)) {
        return false;
      }
      if (term) {
        const hay =
          `${evt.title} ${evt.summary} ${evt.applicationName} ${evt.traceId ?? ''}`.toLowerCase();
        if (!hay.includes(term)) {
          return false;
        }
      }
      return true;
    });
  });

  ngOnInit(): void {
    void this.liveTailService.connect();
  }

  onSearchInput(event: Event): void {
    this.searchTerm.set((event.target as HTMLInputElement).value);
  }

  private kindName(val: number): string {
    switch (val) {
      case 0:
        return 'Log';
      case 1:
        return 'Request';
      case 2:
        return 'Exception';
      case 3:
        return 'HostMetric';
      case 4:
        return 'Alarm';
      default:
        return '';
    }
  }
}
