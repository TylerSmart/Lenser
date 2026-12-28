import {
  Component,
  DestroyRef,
  ElementRef,
  computed,
  effect,
  inject,
  input,
  viewChild,
} from '@angular/core';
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
  Plugin,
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

export interface TelemetryChartMarker {
  readonly index: number;
  readonly label: string;
  readonly tooltipLines?: readonly string[];
}

const COLOR_ROLE_VAR: Record<TelemetryChartColorRole, string> = {
  primary: 'var(--app-chart-1, #1d4ed8)',
  secondary: 'var(--app-chart-2, #7c3aed)',
  tertiary: 'var(--app-chart-3, #0f766e)',
  error: 'var(--mat-sys-error)',
  success: 'var(--app-success)',
  warning: 'var(--app-warning)',
};

export function toRgba(cssColor: string, alpha: number): string {
  const trimmed = cssColor.trim();
  const rgbMatch = trimmed.match(/^rgba?\(\s*([\d.]+)[,\s]+([\d.]+)[,\s]+([\d.]+)/i);
  if (rgbMatch) {
    return `rgba(${rgbMatch[1]}, ${rgbMatch[2]}, ${rgbMatch[3]}, ${alpha})`;
  }

  const srgbMatch = trimmed.match(/^color\(\s*srgb\s+([\d.]+)\s+([\d.]+)\s+([\d.]+)/i);
  if (srgbMatch) {
    const toByte = (v: string): number =>
      Math.round(Math.max(0, Math.min(1, Number.parseFloat(v))) * 255);
    return `rgba(${toByte(srgbMatch[1])}, ${toByte(srgbMatch[2])}, ${toByte(srgbMatch[3])}, ${alpha})`;
  }

  const hexMatch = trimmed.match(/^#([0-9a-f]{3}|[0-9a-f]{6}|[0-9a-f]{8})$/i);
  if (hexMatch) {
    const raw = hexMatch[1];
    const full =
      raw.length === 3 ? `${raw[0]}${raw[0]}${raw[1]}${raw[1]}${raw[2]}${raw[2]}` : raw.slice(0, 6);
    const num = Number.parseInt(full, 16);
    return `rgba(${(num >> 16) & 255}, ${(num >> 8) & 255}, ${num & 255}, ${alpha})`;
  }

  return cssColor;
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
  readonly markers = input<readonly TelemetryChartMarker[]>([]);
  readonly ariaLabel = input.required<string>();
  readonly yAxisUnit = input<string>('');
  readonly suggestedMax = input<number | undefined>(undefined);
  readonly heightPx = input<number>(175);

  protected readonly markerSummary = computed(() =>
    this.markers()
      .map((m) => m.label)
      .join(', '),
  );

  private chartInstance: Chart<'line' | 'bar', (number | null)[], string> | null = null;
  private renderedType: 'line' | 'bar' | null = null;
  private activeMarkers: readonly TelemetryChartMarker[] = [];
  private markerColors = {
    stroke: '#7c3aed',
    badgeBg: 'rgba(124, 58, 237, 0.16)',
    badgeText: '#7c3aed',
    font: "'Roboto', sans-serif",
  };

  private readonly releaseMarkersPlugin: Plugin<'line' | 'bar'> = {
    id: 'lenserReleaseMarkers',
    afterDatasetsDraw: (chart) => {
      if (this.activeMarkers.length === 0) return;
      const xScale = chart.scales['x'];
      const area = chart.chartArea;
      if (!xScale || !area) return;

      const ctx = chart.ctx;
      ctx.save();
      ctx.font = `600 10px ${this.markerColors.font}`;
      ctx.textAlign = 'center';
      ctx.textBaseline = 'middle';

      const placedBoxes: { left: number; right: number; row: number }[] = [];

      for (const marker of this.activeMarkers) {
        const x = xScale.getPixelForValue(marker.index);
        if (!Number.isFinite(x) || x < area.left || x > area.right) {
          continue;
        }

        ctx.save();
        ctx.strokeStyle = this.markerColors.stroke;
        ctx.lineWidth = 1.5;
        ctx.setLineDash([4, 3]);
        ctx.beginPath();
        ctx.moveTo(x, area.top);
        ctx.lineTo(x, area.bottom);
        ctx.stroke();
        ctx.restore();

        const paddingX = 6;
        const boxH = 16;
        const maxBoxW = Math.min(136, Math.max(44, area.width - 8));
        const displayLabel = this.truncateCanvasText(ctx, marker.label, maxBoxW - paddingX * 2);
        const textWidth = ctx.measureText(displayLabel).width;
        const boxW = Math.min(maxBoxW, textWidth + paddingX * 2);
        const boxX = Math.max(area.left, Math.min(area.right - boxW, x - boxW / 2));

        let row = 0;
        while (
          row < 2 &&
          placedBoxes.some((b) => b.row === row && boxX < b.right + 4 && boxX + boxW > b.left - 4)
        ) {
          row++;
        }
        placedBoxes.push({ left: boxX, right: boxX + boxW, row });
        const boxY = area.top + 3 + row * (boxH + 3);

        ctx.fillStyle = this.markerColors.badgeBg;
        ctx.strokeStyle = this.markerColors.stroke;
        ctx.lineWidth = 1;
        ctx.beginPath();
        ctx.roundRect(boxX, boxY, boxW, boxH, 4);
        ctx.fill();
        ctx.stroke();

        ctx.fillStyle = this.markerColors.badgeText;
        ctx.fillText(displayLabel, boxX + boxW / 2, boxY + boxH / 2 + 0.5);
      }

      ctx.restore();
    },
  };

  constructor() {
    effect(() => {
      const canvas = this.chartCanvas()?.nativeElement;
      const probe = this.colorProbe()?.nativeElement;
      const chartType = this.type();
      const xLabels = this.labels();
      const rawDatasets = this.datasets();
      const markers = this.markers();
      const unit = this.yAxisUnit();
      const maxY = this.suggestedMax();

      void this.themeService?.effectiveTheme();
      void this.themeService?.mode();
      void this.themeService?.themeColor();
      void this.themeService?.fontFamily();

      this.activeMarkers = markers;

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

      const config = this.buildConfig(probe, canvas, chartType, xLabels, rawDatasets, unit, maxY);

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

  /** @internal */
  buildConfigForTesting(
    probe: HTMLElement,
  ): ChartConfiguration<'line' | 'bar', (number | null)[], string> {
    this.activeMarkers = this.markers();
    return this.buildConfig(
      probe,
      null,
      this.type(),
      this.labels(),
      this.datasets(),
      this.yAxisUnit(),
      this.suggestedMax(),
    );
  }

  private truncateCanvasText(
    ctx: CanvasRenderingContext2D,
    text: string,
    maxWidth: number,
  ): string {
    if (ctx.measureText(text).width <= maxWidth) {
      return text;
    }
    const ellipsis = '…';
    let trimmed = text;
    while (trimmed.length > 1 && ctx.measureText(`${trimmed}${ellipsis}`).width > maxWidth) {
      trimmed = trimmed.slice(0, -1);
    }
    return `${trimmed}${ellipsis}`;
  }

  private resolveColor(probe: HTMLElement, cssExpr: string, fallback: string): string {
    if (typeof getComputedStyle === 'undefined') {
      return fallback;
    }
    probe.style.setProperty('transition', 'none', 'important');
    probe.style.setProperty('animation', 'none', 'important');
    probe.style.removeProperty('color');
    probe.style.setProperty('color', cssExpr, 'important');
    const resolved = getComputedStyle(probe).color;
    probe.style.removeProperty('color');
    if (!resolved || /^var\(/i.test(resolved)) {
      const varMatch = cssExpr.match(/^var\(\s*(--[^,\s)]+)/);
      if (varMatch && typeof document !== 'undefined') {
        const propVal = getComputedStyle(document.documentElement)
          .getPropertyValue(varMatch[1])
          .trim();
        if (propVal && !/^var\(/i.test(propVal)) {
          return propVal;
        }
      }
      return fallback;
    }
    return resolved;
  }

  private buildConfig(
    probe: HTMLElement,
    canvas: HTMLCanvasElement | null,
    chartType: 'line' | 'bar',
    xLabels: readonly string[],
    rawDatasets: readonly TelemetryChartDataset[],
    yAxisUnit: string,
    suggestedMax: number | undefined,
  ): ChartConfiguration<'line' | 'bar', (number | null)[], string> {
    const isDark =
      this.themeService?.isDark() ??
      (typeof getComputedStyle !== 'undefined' && getComputedStyle(probe).colorScheme === 'dark');
    const fontFamily =
      (typeof getComputedStyle !== 'undefined' ? getComputedStyle(probe).fontFamily : '') ||
      "'Roboto', sans-serif";

    const textMuted = this.resolveColor(probe, 'var(--mat-sys-on-surface-variant)', '#6b7280');
    const textPrimary = this.resolveColor(probe, 'var(--mat-sys-on-surface)', '#1f2937');
    const secondaryAccent = this.resolveColor(probe, COLOR_ROLE_VAR.secondary, '#7c3aed');
    const tooltipSurfaceOpaque = this.resolveColor(
      probe,
      isDark
        ? 'var(--mat-sys-surface-container-highest)'
        : 'var(--mat-sys-surface-container-lowest)',
      isDark ? '#343537' : '#ffffff',
    );
    const tooltipBackground = toRgba(tooltipSurfaceOpaque, 0.97);
    const tooltipBorder = toRgba(
      this.resolveColor(probe, 'var(--mat-sys-outline)', '#64748b'),
      0.55,
    );
    const outline = this.resolveColor(probe, 'var(--mat-sys-outline-variant)', '#cbd5e1');
    const gridColor = toRgba(outline, 0.45);

    this.markerColors = {
      stroke: toRgba(secondaryAccent, 0.78),
      badgeBg: tooltipSurfaceOpaque,
      badgeText: secondaryAccent,
      font: fontFamily,
    };

    const isCompactWidth =
      (canvas?.clientWidth && canvas.clientWidth < 460) ||
      (typeof window !== 'undefined' && window.innerWidth <= 600);

    const datasetUnits = rawDatasets.map((d) => d.unit ?? yAxisUnit);
    const datasetColors: string[] = [];
    const isDense = xLabels.length > 72;

    const chartDatasets: ChartDataset<'line' | 'bar', (number | null)[]>[] = rawDatasets.map(
      (ds) => {
        const strokeColor = this.resolveColor(probe, COLOR_ROLE_VAR[ds.colorRole], '#2563eb');
        datasetColors.push(strokeColor);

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
          backgroundColor: strokeColor,
          pointBackgroundColor: strokeColor,
          pointBorderColor: strokeColor,
          fill: ds.fill
            ? {
                target: 'origin',
                above: toRgba(strokeColor, 0.16),
                below: toRgba(strokeColor, 0.16),
              }
            : false,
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
      plugins: [this.releaseMarkersPlugin],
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
              font: { family: fontFamily, size: 11, weight: 500 },
            },
          },
          tooltip: {
            enabled: true,
            backgroundColor: tooltipBackground,
            multiKeyBackground: tooltipSurfaceOpaque,
            titleColor: textPrimary,
            bodyColor: textPrimary,
            borderColor: tooltipBorder,
            borderWidth: 1,
            cornerRadius: 8,
            padding: 10,
            caretSize: 5,
            boxWidth: 10,
            boxHeight: 10,
            boxPadding: 5,
            bodySpacing: 5,
            titleMarginBottom: 6,
            titleFont: { family: fontFamily, size: 12, weight: 'bold' },
            bodyFont: { family: fontFamily, size: 12 },
            callbacks: {
              labelColor: (context) => {
                const c = datasetColors[context.datasetIndex] ?? textPrimary;
                return {
                  borderColor: c,
                  backgroundColor: c,
                  borderWidth: 1,
                  borderRadius: 2,
                };
              },
              label: (context) => {
                const value = context.parsed.y;
                const formatted =
                  value === null || Number.isNaN(value)
                    ? '—'
                    : Number.isInteger(value)
                      ? value.toLocaleString()
                      : value.toLocaleString(undefined, { maximumFractionDigits: 2 });
                const unit = datasetUnits[context.datasetIndex] ?? '';
                return `${context.dataset.label}: ${formatted}${unit}`;
              },
              afterBody: (items) => {
                const dataIndex = items[0]?.dataIndex;
                if (dataIndex === undefined) {
                  return [];
                }
                const matching = this.activeMarkers.filter((m) => m.index === dataIndex);
                if (matching.length === 0) {
                  return [];
                }
                const lines: string[] = [];
                for (const marker of matching) {
                  if (marker.tooltipLines && marker.tooltipLines.length > 0) {
                    lines.push(...marker.tooltipLines);
                  } else {
                    lines.push(marker.label);
                  }
                }
                return lines.length > 0 ? ['', ...lines] : [];
              },
            },
          },
        },
        scales: {
          x: {
            offset: chartType === 'bar' || Boolean(isCompactWidth) || xLabels.length <= 2,
            ticks: {
              color: textMuted,
              align: 'inner',
              maxTicksLimit: isCompactWidth ? 3 : 6,
              maxRotation: 0,
              autoSkipPadding: isCompactWidth ? 18 : 14,
              padding: 6,
              font: { family: fontFamily, size: 11 },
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
              padding: 6,
              font: { family: fontFamily, size: 11 },
              callback: (val) => {
                if (typeof val !== 'number') {
                  return `${val}${yAxisUnit}`;
                }
                const formatted = Number.isInteger(val)
                  ? val.toLocaleString()
                  : val.toLocaleString(undefined, { maximumFractionDigits: 2 });
                return `${formatted}${yAxisUnit}`;
              },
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
