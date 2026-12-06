import { afterNextRender, ChangeDetectionStrategy, Component, DestroyRef, effect, ElementRef, inject, input, output, signal, viewChild } from '@angular/core';
import type { EChartsOption } from 'echarts';
import type { ECharts } from 'echarts/core';
import { themeOption } from './chartTheme';
import { HudColors, readHudColors } from './hudColors';
import { CHART_ENGINE } from './loadCharts';

/** A chart's option, made from the theme's colors, so the chart can be drawn again in a new theme. */
export type ChartOption = (colors: HudColors) => EChartsOption;

/** What was clicked in a chart: the series and the data point's name, index and value. */
export type ChartClick = { seriesName?: string; name: string; dataIndex: number; value: unknown };

/**
 * A chart (ECharts, in SVG) in the site's theme. It is drawn in the browser only: the server renders its box at its
 * height, so nothing moves when it appears, and ECharts' code loads with the first chart. It reads the HUD tokens
 * where it is and draws again when the theme changes (an era, a primary color) or its box is resized. To screen
 * readers it is one image, named by `label`; what it shows should be on the page in words or a table too.
 */
@Component({
  selector: 'app-chart',
  template: `<div #box class="chart__box" [style.height]="height()"></div>`,
  styles: `
    :host { display: block; }
    .chart__box { width: 100%; }
  `,
  host: { role: 'img', '[attr.aria-label]': 'label()' },
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class ChartComponent {
  private readonly engine = inject(CHART_ENGINE);
  private readonly box = viewChild.required<ElementRef<HTMLDivElement>>('box');
  private readonly chart = signal<ECharts | null>(null);
  /** The theme's colors, read again when the page's theme changes. */
  private readonly colors = signal<HudColors | null>(null);

  readonly option = input.required<ChartOption>();
  readonly label = input.required<string>();
  /** The chart's height, as CSS. */
  readonly height = input('340px');
  /** A click on a data point (a bar, a slice, a point). */
  readonly pointClick = output<ChartClick>();

  constructor() {
    let destroyed = false;
    const cleanups: (() => void)[] = [];
    inject(DestroyRef).onDestroy(() => {
      destroyed = true;
      cleanups.forEach(cleanup => cleanup());
      this.chart()?.dispose();
    });

    afterNextRender(async () => {
      const engine = await this.engine();
      if (destroyed) return;
      const element = this.box().nativeElement;
      const chart = engine.init(element);
      chart.on('click', params => this.pointClick.emit({
        seriesName: params.seriesName,
        name: params.name,
        dataIndex: params.dataIndex,
        value: params.value,
      }));
      this.colors.set(readHudColors(element));

      // The theme is on <html>: its era attribute and the color variables the theme editor sets in its style.
      const themeWatch = new MutationObserver(() => {
        const next = readHudColors(element);
        if (JSON.stringify(next) !== JSON.stringify(this.colors())) this.colors.set(next);
      });
      themeWatch.observe(document.documentElement, { attributes: true, attributeFilter: ['style', 'class', 'data-theme-era'] });
      const resizeWatch = new ResizeObserver(() => chart.resize());
      resizeWatch.observe(element);
      cleanups.push(() => themeWatch.disconnect(), () => resizeWatch.disconnect());
      this.chart.set(chart);
    });

    effect(() => {
      const chart = this.chart();
      const colors = this.colors();
      const option = this.option();
      if (!chart || !colors) return;
      chart.setOption({ ...themeOption(colors), aria: { enabled: false } }, { notMerge: true });
      chart.setOption(option(colors));
    });
  }
}
