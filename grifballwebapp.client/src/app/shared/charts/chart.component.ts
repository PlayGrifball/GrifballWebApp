import { afterNextRender, ChangeDetectionStrategy, Component, DestroyRef, effect, ElementRef, inject, input, output, signal, viewChild, computed, untracked } from '@angular/core';
import type { EChartsOption } from 'echarts';
import type { ECharts } from 'echarts/core';
import { themeOption } from './chartTheme';
import { HudColors, readHudColors } from './hudColors';
import { CHART_ENGINE, ChartEngine } from './loadCharts';

/** A chart's option, made from the theme's colors, so the chart can be drawn again in a new theme. */
export type ChartOption = (colors: HudColors) => EChartsOption;

/** What was clicked in a chart: the series and the data point's name, index and value. */
export type ChartClick = { seriesName?: string; name: string; dataIndex: number; value: unknown };

/** How near the screen a chart is when it starts to load and draw, so it is there by the time it is scrolled to. */
export const CHART_NEAR_SCREEN = '200px 0px';

/**
 * A chart (ECharts, in SVG) in the site's theme. It is drawn in the browser only, once it comes near the screen: the
 * server renders its box at its height, so nothing moves when it appears, and ECharts' code loads with the first chart
 * scrolled to, not with the page (some 400 KB, which a page's first seconds are better without). It reads the HUD
 * tokens where it is and draws again when the theme changes (an era, a primary color) or its box is resized. To screen
 * readers it is one image, named by `label`; what it shows should be on the page in words or a table too.
 */
@Component({
  selector: 'app-chart',
  template: `
    <div #box class="chart__box" [style.height]="height()">
      @if (failed()) {<p class="chart__failed">The chart couldn't load. Reload the page to try again.</p>}
    </div>
  `,
  styles: `
    :host { display: block; }
    .chart__box { width: 100%; }
    .chart__failed { margin: 0; padding: 16px; color: var(--hud-muted); }
  `,
  host: { role: 'img', '[attr.aria-label]': 'label()', '[attr.data-chart]': 'state()' },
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
  /**
   * Where the chart is: waiting (not near the screen yet: nothing loaded), drawing (ECharts loading, or drawing and
   * animating), drawn (all of it on screen), or failed (ECharts couldn't be loaded: its code gone after a deploy, the
   * network down; the box says so). On the host as data-chart, so a test can bring every chart near the screen and wait
   * for it to be drawn.
   */
  readonly state = signal<'waiting' | 'drawing' | 'drawn' | 'failed'>('waiting');
  readonly failed = computed(() => this.state() === 'failed');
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

    const draw = async () => {
      this.state.set('drawing');
      let engine: ChartEngine;
      try {
        engine = await this.engine();
      } catch {
        this.state.set('failed');
        return;
      }
      if (destroyed) return;
      const element = this.box().nativeElement;
      const chart = engine.init(element);
      // ECharts says when a drawing and its animation are done
      chart.on('finished', () => this.state.set('drawn'));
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
    };

    afterNextRender(() => {
      const nearScreen = new IntersectionObserver(entries => {
        if (!entries.some(entry => entry.isIntersecting)) return;
        nearScreen.disconnect();
        void draw();
      }, { rootMargin: CHART_NEAR_SCREEN });
      nearScreen.observe(this.box().nativeElement);
      cleanups.push(() => nearScreen.disconnect());
    });

    effect(() => {
      const chart = this.chart();
      const colors = this.colors();
      const option = this.option();
      if (!chart || !colors) return;
      untracked(() => this.state.set('drawing'));
      chart.setOption({ ...themeOption(colors), aria: { enabled: false } }, { notMerge: true });
      chart.setOption(option(colors));
    });
  }
}
