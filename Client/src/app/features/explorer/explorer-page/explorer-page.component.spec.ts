import { signal } from '@angular/core';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import { MatDialog } from '@angular/material/dialog';
import { MatSnackBar } from '@angular/material/snack-bar';
import { provideRouter } from '@angular/router';
import { of } from 'rxjs';
import { ObservabilityContextService } from '../../../core/services/observability-context/observability-context.service';
import { TelemetryService } from '../../../core/services/telemetry/telemetry.service';
import { ExplorerPageComponent } from './explorer-page.component';

describe('ExplorerPageComponent', () => {
  it('queries requests and logs on init', async () => {
    const mockTelemetry = {
      searchRequests: vi.fn().mockReturnValue(
        of({
          items: [
            {
              id: 'r-1',
              traceId: '0123456789abcdef0123456789abcdef',
              spanId: '0123456789abcdef',
              applicationId: 'a-1',
              applicationName: 'Lenser',
              timestamp: '2026-12-05T00:00:00Z',
              method: 'GET',
              routeTemplate: '/.env',
              path: '/.env',
              queryString: null,
              statusCode: 404,
              durationMs: 3.1,
              clientIp: '10.0.0.1',
              threatTags: 1,
              threatTagNames: ['DotEnvProbe'],
            },
          ],
          totalCount: 1,
          pageNumber: 1,
          pageSize: 50,
          totalPages: 1,
          hasPreviousPage: false,
          hasNextPage: false,
        }),
      ),
      searchLogs: vi.fn().mockReturnValue(
        of({
          items: [],
          totalCount: 0,
          pageNumber: 1,
          pageSize: 50,
          totalPages: 0,
          hasPreviousPage: false,
          hasNextPage: false,
        }),
      ),
      getEndpointLeaderboard: vi.fn().mockReturnValue(
        of({
          items: [],
          totalCount: 0,
          pageNumber: 1,
          pageSize: 25,
          totalPages: 0,
          hasPreviousPage: false,
          hasNextPage: false,
        }),
      ),
    };

    await TestBed.configureTestingModule({
      imports: [ExplorerPageComponent],
      providers: [
        provideRouter([]),
        { provide: TelemetryService, useValue: mockTelemetry },
        {
          provide: ObservabilityContextService,
          useValue: {
            selectedApplicationIds: signal<readonly string[]>([]),
            selectedApplicationId: signal<string | null>(null),
            selectedEnvironment: signal<number | null>(null),
            selectedTimeRange: signal('24h'),
            getTimeWindow: () => ({
              from: '2026-12-04T00:00:00Z',
              to: '2026-12-05T00:00:00Z',
            }),
          },
        },
        { provide: MatDialog, useValue: { open: vi.fn() } },
        { provide: MatSnackBar, useValue: { open: vi.fn() } },
      ],
    }).compileComponents();

    const fixture: ComponentFixture<ExplorerPageComponent> =
      TestBed.createComponent(ExplorerPageComponent);
    fixture.detectChanges();

    expect(fixture.nativeElement.textContent).toContain('/.env');
    expect(fixture.nativeElement.textContent).toContain('DotEnvProbe');
    expect(fixture.nativeElement.querySelector('table[mat-table]')).not.toBeNull();
    expect(
      fixture.nativeElement.querySelector('[data-testid="explorer-requests-paginator"]'),
    ).not.toBeNull();

    fixture.componentInstance.onRequestsPageChange({
      pageIndex: 1,
      pageSize: 10,
      length: 30,
      previousPageIndex: 0,
    });
    expect(mockTelemetry.searchRequests).toHaveBeenLastCalledWith(
      expect.objectContaining({ page: 2, pageSize: 10 }),
    );

    fixture.componentInstance.onLogsPageChange({
      pageIndex: 2,
      pageSize: 25,
      length: 80,
      previousPageIndex: 1,
    });
    expect(mockTelemetry.searchLogs).toHaveBeenLastCalledWith(
      expect.objectContaining({ page: 3, pageSize: 25 }),
    );
  });
});
