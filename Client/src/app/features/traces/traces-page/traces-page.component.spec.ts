import { signal } from '@angular/core';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import { MatSnackBar } from '@angular/material/snack-bar';
import { provideRouter } from '@angular/router';
import { Observable, Subject, of } from 'rxjs';
import { ObservabilityContextService } from '../../../core/services/observability-context/observability-context.service';
import { TelemetryService } from '../../../core/services/telemetry/telemetry.service';
import { TracesPageComponent } from './traces-page.component';

describe('TracesPageComponent', () => {
  it('loads traces and renders root operation', async () => {
    const mockTelemetry = {
      searchTraces: vi.fn().mockReturnValue(
        of({
          items: [
            {
              traceId: '0123456789abcdef0123456789abcdef',
              applicationId: 'a-1',
              applicationName: 'WhereHouse',
              rootOperation: 'GET /api/items',
              method: 'GET',
              statusCode: 200,
              totalDurationMs: 44.2,
              spanCount: 3,
              sqlSpanCount: 1,
              httpSpanCount: 1,
              logCount: 2,
              hasErrors: false,
              startedAt: '2026-12-05T00:00:00Z',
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
    };

    await TestBed.configureTestingModule({
      imports: [TracesPageComponent],
      providers: [
        provideRouter([]),
        { provide: TelemetryService, useValue: mockTelemetry },
        {
          provide: ObservabilityContextService,
          useValue: {
            selectedApplicationIds: signal<readonly string[]>([]),
            selectedApplicationId: signal<string | null>(null),
            selectedTimeRange: signal('24h'),
            getTimeWindow: () => ({
              from: '2026-12-04T00:00:00Z',
              to: '2026-12-05T00:00:00Z',
            }),
          },
        },
        { provide: MatSnackBar, useValue: { open: vi.fn() } },
      ],
    }).compileComponents();

    const fixture: ComponentFixture<TracesPageComponent> =
      TestBed.createComponent(TracesPageComponent);
    fixture.detectChanges();

    expect(fixture.nativeElement.textContent).toContain('GET /api/items');
    expect(fixture.nativeElement.textContent).toContain('3 spans');
    expect(fixture.nativeElement.querySelector('table[mat-table]')).not.toBeNull();
    expect(fixture.nativeElement.querySelector('mat-paginator')).not.toBeNull();

    fixture.componentInstance.onPageChange({
      pageIndex: 1,
      pageSize: 10,
      length: 30,
      previousPageIndex: 0,
    });
    expect(mockTelemetry.searchTraces).toHaveBeenLastCalledWith(
      expect.objectContaining({ page: 2, pageSize: 10 }),
    );
  });

  it('unsubscribes from in-flight trace request when applyFilters is called again', () => {
    const firstTeardown = vi.fn();
    const secondResponse$ = new Subject<{
      items: unknown[];
      totalCount: number;
      pageNumber: number;
      pageSize: number;
      totalPages: number;
      hasPreviousPage: boolean;
      hasNextPage: boolean;
    }>();

    const searchTraces = vi
      .fn()
      .mockReturnValueOnce(
        new Observable(() => {
          return () => firstTeardown();
        }),
      )
      .mockReturnValueOnce(secondResponse$);

    TestBed.configureTestingModule({
      imports: [TracesPageComponent],
      providers: [
        provideRouter([]),
        { provide: TelemetryService, useValue: { searchTraces } },
        {
          provide: ObservabilityContextService,
          useValue: {
            selectedApplicationIds: signal<readonly string[]>([]),
            selectedApplicationId: signal<string | null>(null),
            selectedTimeRange: signal('24h'),
            getTimeWindow: () => ({
              from: '2026-12-04T00:00:00Z',
              to: '2026-12-05T00:00:00Z',
            }),
          },
        },
        { provide: MatSnackBar, useValue: { open: vi.fn() } },
      ],
    });

    const fixture = TestBed.createComponent(TracesPageComponent);
    fixture.detectChanges();

    expect(searchTraces).toHaveBeenCalledTimes(1);
    expect(firstTeardown).not.toHaveBeenCalled();

    fixture.componentInstance.applyFilters();
    expect(searchTraces).toHaveBeenCalledTimes(2);
    expect(firstTeardown).toHaveBeenCalledTimes(1);

    secondResponse$.next({
      items: [
        {
          traceId: 'fedcba9876543210fedcba9876543210',
          applicationId: 'a-2',
          applicationName: 'Lenser',
          rootOperation: 'GET /api/fresh-traces',
          method: 'GET',
          statusCode: 200,
          totalDurationMs: 12.5,
          spanCount: 2,
          sqlSpanCount: 1,
          httpSpanCount: 0,
          logCount: 0,
          hasErrors: false,
          startedAt: '2026-12-05T01:00:00Z',
        },
      ],
      totalCount: 1,
      pageNumber: 1,
      pageSize: 25,
      totalPages: 1,
      hasPreviousPage: false,
      hasNextPage: false,
    });
    fixture.detectChanges();

    expect(fixture.nativeElement.textContent).toContain('GET /api/fresh-traces');
  });
});
