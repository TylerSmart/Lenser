import { ComponentFixture, TestBed } from '@angular/core/testing';
import type { ChartDataset, ComplexFillTarget, TooltipItem } from 'chart.js';
import { ThemeService } from '../../../core/services/theme/theme.service';
import { TelemetryChartComponent, toRgba } from './telemetry-chart.component';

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

  it('converts rgb, rgba, color(srgb), and hex colors in toRgba()', () => {
    expect(toRgba('rgb(29, 78, 216)', 0.16)).toBe('rgba(29, 78, 216, 0.16)');
    expect(toRgba('rgba(29, 78, 216, 0.9)', 0.5)).toBe('rgba(29, 78, 216, 0.5)');
    expect(toRgba('color(srgb 1 0.5 0)', 0.97)).toBe('rgba(255, 128, 0, 0.97)');
    expect(toRgba('#fff', 0.97)).toBe('rgba(255, 255, 255, 0.97)');
    expect(toRgba('#0f766e', 0.16)).toBe('rgba(15, 118, 110, 0.16)');
    expect(toRgba('#1d4ed8ff', 0.45)).toBe('rgba(29, 78, 216, 0.45)');
  });

  it('hardens probe against transitions, cleans up inline color, and preserves distinct series & readable tooltip colors across passes and themes', () => {
    const probe = fixture.nativeElement.querySelector('.color-probe') as HTMLElement;
    expect(probe).not.toBeNull();

    const rootStyle = document.documentElement.style;
    const setLightTokens = (): void => {
      rootStyle.setProperty('--mat-sys-on-surface-variant', 'rgb(68, 71, 78)');
      rootStyle.setProperty('--mat-sys-on-surface', 'rgb(26, 27, 31)');
      rootStyle.setProperty('--mat-sys-surface-container-lowest', 'rgb(255, 255, 255)');
      rootStyle.setProperty('--mat-sys-surface-container-highest', 'rgb(227, 226, 230)');
      rootStyle.setProperty('--mat-sys-outline', 'rgb(116, 119, 127)');
      rootStyle.setProperty('--mat-sys-outline-variant', 'rgb(196, 198, 208)');
    };
    const setDarkTokens = (): void => {
      rootStyle.setProperty('--mat-sys-on-surface-variant', 'rgb(224, 226, 236)');
      rootStyle.setProperty('--mat-sys-on-surface', 'rgb(227, 226, 230)');
      rootStyle.setProperty('--mat-sys-surface-container-lowest', 'rgb(13, 14, 17)');
      rootStyle.setProperty('--mat-sys-surface-container-highest', 'rgb(52, 53, 55)');
      rootStyle.setProperty('--mat-sys-outline', 'rgb(142, 144, 153)');
      rootStyle.setProperty('--mat-sys-outline-variant', 'rgb(68, 71, 78)');
    };

    try {
      themeService.setMode('light');
      setLightTokens();
      fixture.detectChanges();

      const pass1 = fixture.componentInstance.buildConfigForTesting(probe);
      expect(probe.style.getPropertyValue('transition')).toBe('none');
      expect(probe.style.getPropertyPriority('transition')).toBe('important');
      expect(probe.style.getPropertyValue('animation')).toBe('none');
      expect(probe.style.getPropertyPriority('animation')).toBe('important');
      expect(probe.style.color).toBe('');

      const pass2 = fixture.componentInstance.buildConfigForTesting(probe);
      expect(probe.style.color).toBe('');

      const ds1 = pass1.data.datasets as ChartDataset<'line', (number | null)[]>[];
      const ds2 = pass2.data.datasets as ChartDataset<'line', (number | null)[]>[];

      // Series colors stay distinct across repeated passes (never collapse to the last series color)
      expect(ds1[0].borderColor).not.toBe(ds1[1].borderColor);
      expect(ds2[0].borderColor).toBe(ds1[0].borderColor);
      expect(ds2[1].borderColor).toBe(ds1[1].borderColor);

      // Filled line series keep solid marker/swatch colors and translucent ComplexFillTarget area fill
      expect(ds2[0].backgroundColor).toBe(ds2[0].borderColor);
      expect(ds2[0].pointBackgroundColor).toBe(ds2[0].borderColor);
      expect(ds2[0].fill).toEqual({
        target: 'origin',
        above: toRgba(String(ds2[0].borderColor), 0.16),
        below: toRgba(String(ds2[0].borderColor), 0.16),
      } satisfies ComplexFillTarget);
      expect(ds2[1].fill).toBe(false);

      // Tooltip colors stay high-contrast and never collide
      const lightTooltip = pass2.options?.plugins?.tooltip;
      expect(lightTooltip?.backgroundColor).toBe('rgba(255, 255, 255, 0.97)');
      expect(lightTooltip?.multiKeyBackground).toBe('rgb(255, 255, 255)');
      expect(lightTooltip?.titleColor).toBe('rgb(26, 27, 31)');
      expect(lightTooltip?.bodyColor).toBe('rgb(26, 27, 31)');
      expect(lightTooltip?.backgroundColor).not.toBe(lightTooltip?.titleColor);

      const labelColorFn = lightTooltip?.callbacks?.labelColor as
        | ((ctx: TooltipItem<'line'>) => {
            borderColor: string;
            backgroundColor: string;
            borderWidth: number;
            borderRadius: number;
          })
        | undefined;
      expect(labelColorFn).toBeDefined();
      const swatch0 = labelColorFn?.({ datasetIndex: 0 } as TooltipItem<'line'>);
      expect(swatch0).toEqual({
        borderColor: String(ds2[0].borderColor),
        backgroundColor: String(ds2[0].borderColor),
        borderWidth: 1,
        borderRadius: 2,
      });

      // X-axis keeps autoSkipPadding so labels never touch on narrow mobile widths
      expect(pass2.options?.scales?.['x']?.ticks?.autoSkipPadding).toBe(14);

      // Y-axis tick callback formats integers & decimals cleanly
      const yTickCb = pass2.options?.scales?.['y']?.ticks?.callback as
        ((val: string | number) => string) | undefined;
      expect(yTickCb?.(1000)).toBe('1,000%');
      expect(yTickCb?.(12.3456)).toBe('12.35%');

      // Dark mode tooltip switches to elevated dark container surface
      themeService.setMode('dark');
      setDarkTokens();
      fixture.detectChanges();

      const darkConfig = fixture.componentInstance.buildConfigForTesting(probe);
      const darkTooltip = darkConfig.options?.plugins?.tooltip;
      expect(darkTooltip?.backgroundColor).toBe('rgba(52, 53, 55, 0.97)');
      expect(darkTooltip?.multiKeyBackground).toBe('rgb(52, 53, 55)');
      expect(darkTooltip?.titleColor).toBe('rgb(227, 226, 230)');
      expect(darkTooltip?.backgroundColor).not.toBe(darkTooltip?.titleColor);
    } finally {
      for (const prop of [
        '--mat-sys-on-surface-variant',
        '--mat-sys-on-surface',
        '--mat-sys-surface-container-lowest',
        '--mat-sys-surface-container-highest',
        '--mat-sys-outline',
        '--mat-sys-outline-variant',
      ]) {
        rootStyle.removeProperty(prop);
      }
    }
  });

  it('exposes marker summary on canvas attributes and appends marker tooltip lines via afterBody', () => {
    fixture.componentRef.setInput('markers', [
      {
        index: 1,
        label: 'Release v1.12.2',
        tooltipLines: ['Release: Lenser v1.12.2 (first seen 10:01 AM)'],
      },
    ]);
    fixture.detectChanges();

    const canvas = fixture.nativeElement.querySelector('canvas') as HTMLCanvasElement;
    expect(canvas.getAttribute('data-marker-labels')).toBe('Release v1.12.2');
    expect(canvas.getAttribute('aria-label')).toBe('CPU utilization chart — Release v1.12.2');

    const probe = fixture.nativeElement.querySelector('.color-probe') as HTMLElement;
    const config = fixture.componentInstance.buildConfigForTesting(probe);
    const afterBody = config.options?.plugins?.tooltip?.callbacks?.afterBody as
      ((items: TooltipItem<'line'>[]) => string[]) | undefined;
    expect(afterBody).toBeDefined();
    expect(afterBody?.([{ dataIndex: 1 } as TooltipItem<'line'>])).toEqual([
      '',
      'Release: Lenser v1.12.2 (first seen 10:01 AM)',
    ]);
    expect(afterBody?.([{ dataIndex: 0 } as TooltipItem<'line'>])).toEqual([]);
  });
});
