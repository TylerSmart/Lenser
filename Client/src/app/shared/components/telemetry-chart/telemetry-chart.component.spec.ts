import { ComponentFixture, TestBed } from '@angular/core/testing';
import { TelemetryChartComponent } from './telemetry-chart.component';

describe('TelemetryChartComponent', () => {
  let fixture: ComponentFixture<TelemetryChartComponent>;

  beforeEach(async () => {
    await TestBed.configureTestingModule({
      imports: [TelemetryChartComponent],
    }).compileComponents();

    fixture = TestBed.createComponent(TelemetryChartComponent);
    fixture.componentRef.setInput('type', 'line');
    fixture.componentRef.setInput('labels', ['10:00', '10:01']);
    fixture.componentRef.setInput('datasets', [
      { label: 'CPU %', data: [25, 48.5], colorRole: 'primary', fill: true, unit: '%' },
    ]);
    fixture.componentRef.setInput('ariaLabel', 'CPU utilization chart');
    fixture.componentRef.setInput('yAxisUnit', '%');
    fixture.detectChanges();
  });

  it('renders the canvas with aria-label and configured height', () => {
    const canvas = fixture.nativeElement.querySelector('canvas') as HTMLCanvasElement;
    expect(canvas).not.toBeNull();
    expect(canvas.getAttribute('aria-label')).toBe('CPU utilization chart');
    const wrap = fixture.nativeElement.querySelector('.chart-wrap') as HTMLElement;
    expect(wrap.style.height).toBe('175px');
  });
});
