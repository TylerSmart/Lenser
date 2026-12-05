import { ComponentFixture, TestBed } from '@angular/core/testing';
import { MatDialog } from '@angular/material/dialog';
import { MatSnackBar } from '@angular/material/snack-bar';
import { ActivatedRoute, convertToParamMap, provideRouter } from '@angular/router';
import { of } from 'rxjs';
import { TelemetryService } from '../../../core/services/telemetry/telemetry.service';
import { TraceWaterfallPageComponent } from './trace-waterfall-page.component';

describe('TraceWaterfallPageComponent', () => {
  it('renders span waterfall nodes and correlated logs', async () => {
    const mockTelemetry = {
      getTraceWaterfall: vi.fn().mockReturnValue(
        of({
          traceId: '0123456789abcdef0123456789abcdef',
          startedAt: '2026-12-05T00:00:00Z',
          totalDurationMs: 120,
          spanCount: 2,
          errorCount: 0,
          nodes: [
            {
              spanId: '1111111111111111',
              parentSpanId: null,
              depth: 0,
              kind: 'InboundRequest',
              applicationId: 'a-1',
              applicationName: 'WhereHouse',
              operationName: 'GET /api/items',
              target: '/api/items',
              method: 'GET',
              statusCode: 200,
              success: true,
              timestamp: '2026-12-05T00:00:00Z',
              startOffsetMs: 0,
              durationMs: 120,
              metadataJson: null,
              inboundRequestId: 'r-1',
            },
            {
              spanId: '2222222222222222',
              parentSpanId: '1111111111111111',
              depth: 1,
              kind: 'EfCoreSql',
              applicationId: 'a-1',
              applicationName: 'WhereHouse',
              operationName: 'SELECT * FROM Items',
              target: 'WhereHouseDb',
              method: null,
              statusCode: null,
              success: true,
              timestamp: '2026-12-05T00:00:00.010Z',
              startOffsetMs: 10,
              durationMs: 20,
              metadataJson: '{"sql":"SELECT * FROM Items"}',
              inboundRequestId: null,
            },
          ],
          logs: [
            {
              id: 'l-1',
              applicationId: 'a-1',
              applicationName: 'WhereHouse',
              sourceRole: 0,
              level: 2,
              category: 'ItemsController',
              message: 'Fetched items list',
              messageTemplate: null,
              propertiesJson: null,
              traceId: '0123456789abcdef0123456789abcdef',
              spanId: '1111111111111111',
              appVersion: '1.0.0',
              timestamp: '2026-12-05T00:00:00.005Z',
            },
          ],
        }),
      ),
    };

    await TestBed.configureTestingModule({
      imports: [TraceWaterfallPageComponent],
      providers: [
        provideRouter([]),
        { provide: TelemetryService, useValue: mockTelemetry },
        { provide: MatDialog, useValue: { open: vi.fn() } },
        { provide: MatSnackBar, useValue: { open: vi.fn() } },
        {
          provide: ActivatedRoute,
          useValue: {
            paramMap: of(convertToParamMap({ traceId: '0123456789abcdef0123456789abcdef' })),
          },
        },
      ],
    }).compileComponents();

    const fixture: ComponentFixture<TraceWaterfallPageComponent> = TestBed.createComponent(
      TraceWaterfallPageComponent,
    );
    fixture.detectChanges();

    expect(fixture.nativeElement.textContent).toContain('GET /api/items');
    expect(fixture.nativeElement.textContent).toContain('SELECT * FROM Items');
    expect(fixture.nativeElement.textContent).toContain('Fetched items list');
  });
});
