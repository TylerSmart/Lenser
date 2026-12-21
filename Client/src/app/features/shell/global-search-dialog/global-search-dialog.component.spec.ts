import { ComponentFixture, TestBed } from '@angular/core/testing';
import { MatDialogRef } from '@angular/material/dialog';
import { provideRouter } from '@angular/router';
import { of } from 'rxjs';
import { TelemetryService } from '../../../core/services/telemetry/telemetry.service';
import { GlobalSearchDialogComponent } from './global-search-dialog.component';

describe('GlobalSearchDialogComponent', () => {
  let fixture: ComponentFixture<GlobalSearchDialogComponent>;
  let mockTelemetry: { globalSearch: ReturnType<typeof vi.fn> };

  beforeEach(async () => {
    mockTelemetry = {
      globalSearch: vi.fn().mockReturnValue(
        of({
          query: 'gpu-ollama-box',
          hits: [
            {
              kind: 'Host',
              id: 'host-1',
              title: 'gpu-ollama-box',
              subtitle: 'HostAgent · NVIDIA RTX 4090',
              route: '/hosts/host-1',
            },
          ],
        }),
      ),
    };

    await TestBed.configureTestingModule({
      imports: [GlobalSearchDialogComponent],
      providers: [
        provideRouter([]),
        { provide: TelemetryService, useValue: mockTelemetry },
        { provide: MatDialogRef, useValue: { close: vi.fn() } },
      ],
    }).compileComponents();

    fixture = TestBed.createComponent(GlobalSearchDialogComponent);
    fixture.detectChanges();
  });

  it('executes global search and displays section headers, quick actions, and hits', () => {
    const comp = fixture.componentInstance;
    expect(fixture.nativeElement.textContent).toContain('Quick Actions');

    comp.executeSearch('gpu-ollama-box');
    fixture.detectChanges();

    expect(mockTelemetry.globalSearch).toHaveBeenCalledWith('gpu-ollama-box', 20);
    expect(fixture.nativeElement.textContent).toContain('Telemetry Results');
    expect(fixture.nativeElement.textContent).toContain('gpu-ollama-box');

    comp.onArrowDown(new KeyboardEvent('keydown', { key: 'ArrowDown' }));
    comp.onArrowUp(new KeyboardEvent('keydown', { key: 'ArrowUp' }));
  });
});
