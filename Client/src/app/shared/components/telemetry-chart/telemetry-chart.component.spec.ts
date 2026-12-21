import { ComponentFixture, TestBed } from '@angular/core/testing';
import { ThemeService } from '../../../core/services/theme/theme.service';
import { TelemetryChartComponent } from './telemetry-chart.component';

describe('TelemetryChartComponent', () => {
  let fixture: ComponentFixture<TelemetryChartComponent>;
  let themeService: ThemeService;

  beforeEach(async () => {
    await TestBed.configureTestingModule({
      imports: [TelemetryChartComponent],
      providers: [ThemeService],
    }).compileComponents();

    themeService = TestBed.inject(ThemeService);
    fixture = TestBed.createComponent(TelemetryChartComponent);
    fixture.componentRef.setInput('type', 'line');
    fixture.componentRef.setInput('labels', ['10:00', '10:01']);
    fixture.componentRef.setInput('datasets', [
      { label: 'CPU %', data: [25, 48.5], colorRole: 'primary', fill: true, unit: '%' },
      { label: 'RAM %', data: [40, 52.0], colorRole: 'tertiary', dashed: true, unit: '%' },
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

  it('keeps distinct, theme-color-independent chart tokens and updates cleanly on Light/Dark switches', () => {
    const style = document.documentElement.style;
    const readTokens = (): string[] => [
      style.getPropertyValue('--app-chart-1').trim(),
      style.getPropertyValue('--app-chart-2').trim(),
      style.getPropertyValue('--app-chart-3').trim(),
      style.getPropertyValue('--app-chart-4').trim(),
    ];

    themeService.setMode('light');
    themeService.setThemeColor('azure');
    fixture.detectChanges();

    const lightTokens = readTokens();
    expect(new Set(lightTokens).size).toBe(4);

    for (const colorId of ['red', 'amber', 'green']) {
      themeService.setThemeColor(colorId);
      fixture.detectChanges();
      expect(readTokens()).toEqual(lightTokens);
    }

    themeService.setMode('dark');
    fixture.detectChanges();
    const darkTokens = readTokens();
    expect(new Set(darkTokens).size).toBe(4);
    expect(darkTokens).not.toEqual(lightTokens);
  });
});
