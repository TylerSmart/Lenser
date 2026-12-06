import { Component, DestroyRef, ElementRef, effect, inject, input, viewChild } from '@angular/core';
import {
  BarController,
  BarElement,
  CategoryScale,
  Chart,
  ChartConfiguration,
  ChartDataset,
  Filler,
  Legend,
  LinearScale,
  LineController,
  LineElement,
  PointElement,
  Tooltip,
} from 'chart.js';
import { ThemeService } from '../../../core/services/theme/theme.service';

Chart.register(
  CategoryScale,
  LinearScale,
  BarController,
  BarElement,
  LineController,
  LineElement,
  PointElement,
  Filler,
  Tooltip,
  Legend,
);

export type TelemetryChartColorRole =
  'primary' | 'secondary' | 'tertiary' | 'error' | 'success' | 'warning';

export interface TelemetryChartDataset {
  readonly label: string;
  readonly data: readonly (number | null)[];
  readonly colorRole: TelemetryChartColorRole;
  readonly dashed?: boolean;
  readonly fill?: boolean;
  readonly unit?: string;
}

const COLOR_ROLE_VAR: Record<TelemetryChartColorRole, string> = {
  primary: 'var(--mat-sys-primary)',
  secondary: 'var(--mat-sys-secondary)',
  tertiary: 'var(--mat-sys-tertiary)',
  error: 'var(--mat-sys-error)',
  success: 'var(--app-success)',
  warning: 'var(--app-warning)',
};

function toRgba(cssColor: string, alpha: number): string {
  const match = cssColor.match(/^rgba?\(\s*([\d.]+)[,\s]+([\d.]+)[,\s]+([\d.]+)/i);
  if (!match) {
    return cssColor;
  }
  return `rgba(${match[1]}, ${match[2]}, ${match[3]}, ${alpha})`;
}

@Component({
  selector: 'app-telemetry-chart',
  templateUrl: './telemetry-chart.component.html',
  styleUrl: './telemetry-chart.component.scss',
})
export class TelemetryChartComponent {
  private readonly themeService = inject(ThemeService, { optional: true });
  private readonly destroyRef = inject(DestroyRef);

  private readonly chartCanvas = viewChild<ElementRef<HTMLCanvasElement>>('chartCanvas');
  private readonly colorProbe = viewChild<ElementRef<HTMLElement>>('colorProbe');

  readonly type = input<'line' | 'bar'>('line');
  readonly labels = input.required<readonly string[]>();
  readonly datasets = input.required<readonly TelemetryChartDataset[]>();
  readonly ariaLabel = input.required<string>();
  readonly yAxisUnit = input<string>('');
  readonly suggestedMax = input<number | undefined>(undefined);
  readonly heightPx = input<number>(175);

  private chartInstance: Chart<'line' | 'bar', (number | null)[], string> | null = null;
  private renderedType: 'line' | 'bar' | null = null;

  constructor() {
    effect(() => {
      const canvas = this.chartCanvas()?.nativeElement;
      const probe = this.colorProbe()?.nativeElement;
      const chartType = this.type();
      const xLabels = this.labels();
      const rawDatasets = this.datasets();
      const unit = this.yAxisUnit();
      const maxY = this.suggestedMax();

      // Track theme changes so Light/Dark/Palette toggles repaint Canvas colors immediately.
      void this.themeService?.mode();
      void this.themeService?.primaryPalette();
      void this.themeService?.secondaryPalette();
      void this.themeService?.tertiaryPalette();

      if (!canvas || !probe) {
        return;
      }

      if (typeof navigator !== 'undefined' && /jsdom/i.test(navigator.userAgent)) {
        return;
      }

      const ctx = (() => {
        try {
          return canvas.getContext('2d');
        } catch {
          return null;
        }
      })();
      if (!ctx) {
        return;
      }

      const config = this.buildConfig(probe, chartType, xLabels, rawDatasets, unit, maxY);

      if (this.chartInstance && this.renderedType === chartType) {
        this.chartInstance.data = config.data;
        if (config.options) {
          this.chartInstance.options = config.options;
        }
        this.chartInstance.update('none');
      } else {
        this.chartInstance?.destroy();
        this.chartInstance = new Chart(ctx, config);
        this.renderedType = chartType;
      }
    });

    this.destroyRef.onDestroy(() => {
      this.chartInstance?.destroy();
      this.chartInstance = null;
    });
  }

  private resolveColor(probe: HTMLElement, cssExpr: string, fallback: string): string {
    if (typeof getComputedStyle === 'undefined') {
      return fallback;
    }
    probe.style.color = cssExpr;
    const resolved = getComputedStyle(probe).color;
    return resolved || fallback;
  }

  private buildConfig(
    probe: HTMLElement,
    chartType: 'line' | 'bar',
    xLabels: readonly string[],
    rawDatasets: readonly TelemetryChartDataset[],
    yAxisUnit: string,
    suggestedMax: number | undefined,
  ): ChartConfiguration<'line' | 'bar', (number | null)[], string> {
    const textMuted = this.resolveColor(probe, 'var(--mat-sys-on-surface-variant)', '#6b7280');
    const textPrimary = this.resolveColor(probe, 'var(--mat-sys-on-surface)', '#1f2937');
    const surfaceTooltip = this.resolveColor(
      probe,
      'var(--mat-sys-surface-container-highest)',
      '#1e293b',
    );
    const outline = this.resolveColor(probe, 'var(--mat-sys-outline-variant)', '#cbd5e1');
    const gridColor = toRgba(outline, 0.35);

    const datasetUnits = rawDatasets.map((d) => d.unit ?? yAxisUnit);
    const isDense = xLabels.length > 72;

    const chartDatasets: ChartDataset<'line' | 'bar', (number | null)[]>[] = rawDatasets.map(
      (ds) => {
        const strokeColor = this.resolveColor(probe, COLOR_ROLE_VAR[ds.colorRole], '#2563eb');
        if (chartType === 'bar') {
          const barDataset: ChartDataset<'bar', (number | null)[]> = {
            type: 'bar',
            label: ds.label,
            data: [...ds.data],
            backgroundColor: toRgba(strokeColor, 0.85),
            borderColor: strokeColor,
            borderWidth: isDense ? 0 : 1,
            borderRadius: isDense ? 1 : 3,
            maxBarThickness: 22,
            categoryPercentage: isDense ? 0.92 : 0.8,
            barPercentage: isDense ? 0.95 : 0.9,
          };
          return barDataset;
        }

        const lineDataset: ChartDataset<'line', (number | null)[]> = {
          type: 'line',
          label: ds.label,
          data: [...ds.data],
          borderColor: strokeColor,
          backgroundColor: ds.fill ? toRgba(strokeColor, 0.16) : strokeColor,
          fill: ds.fill ?? false,
          borderWidth: 2,
          borderDash: ds.dashed ? [5, 4] : [],
          tension: 0.25,
          spanGaps: true,
          pointRadius: xLabels.length <= 2 ? 4 : isDense ? 0 : 2,
          pointHoverRadius: 5,
          pointHitRadius: 10,
        };
        return lineDataset;
      },
    );

    return {
      type: chartType,
      data: {
        labels: [...xLabels],
        datasets: chartDatasets,
      },
      options: {
        responsive: true,
        maintainAspectRatio: false,
        animation: false,
        interaction: {
          mode: 'index',
          intersect: false,
        },
        plugins: {
          legend: {
            display: true,
            position: 'top',
            align: 'end',
            labels: {
              color: textMuted,
              boxWidth: 10,
              boxHeight: 10,
              usePointStyle: true,
              font: { size: 11 },
            },
          },
          tooltip: {
            enabled: true,
            backgroundColor: surfaceTooltip,
            titleColor: textPrimary,
            bodyColor: textPrimary,
            borderColor: outline,
            borderWidth: 1,
            padding: 8,
            callbacks: {
              label: (context) => {
                const value = context.parsed.y;
                const formatted =
                  value === null || Number.isNaN(value)
                    ? '—'
                    : Number.isInteger(value)
                      ? value.toLocaleString()
                      : value.toLocaleString(undefined, { maximumFractionDigits: 2 });
                const unit = datasetUnits[context.datasetIndex] ?? '';
                return ` ${context.dataset.label}: ${formatted}${unit}`;
              },
            },
          },
        },
        scales: {
          x: {
            ticks: {
              color: textMuted,
              maxTicksLimit: 6,
              maxRotation: 0,
              font: { size: 10 },
            },
            grid: {
              color: gridColor,
              drawTicks: false,
            },
            border: {
              color: outline,
            },
          },
          y: {
            beginAtZero: true,
            suggestedMax,
            ticks: {
              color: textMuted,
              maxTicksLimit: 4,
              font: { size: 10 },
              callback: (val) => `${val}${yAxisUnit}`,
            },
            grid: {
              color: gridColor,
              drawTicks: false,
            },
            border: {
              color: outline,
            },
          },
        },
      },
    };
  }
}
