import { InjectionToken } from '@angular/core';
import type { ECharts } from 'echarts/core';

/** What a chart needs of ECharts: making a chart in an element. */
export type ChartEngine = {
  init(element: HTMLElement): ECharts;
};

/**
 * Loads ECharts (its own chunk: only pages with a chart pay for it), with the chart types and parts the site's charts
 * use, drawing in SVG. Loads once.
 */
let loading: Promise<ChartEngine> | null = null;

export function loadCharts(): Promise<ChartEngine> {
  loading ??= Promise.all([
    import('echarts/core'),
    import('echarts/charts'),
    import('echarts/components'),
    import('echarts/features'),
    import('echarts/renderers'),
  ]).then(([core, charts, components, features, renderers]) => {
    core.use([
      charts.LineChart, charts.BarChart, charts.ScatterChart, charts.PieChart, charts.RadarChart, charts.HeatmapChart,
      components.GridComponent, components.TooltipComponent, components.LegendComponent, components.RadarComponent,
      components.CalendarComponent, components.VisualMapComponent, components.MarkPointComponent,
      components.MarkLineComponent, components.DataZoomInsideComponent, components.AriaComponent,
      features.LabelLayout, features.UniversalTransition, renderers.SVGRenderer,
    ]);
    return { init: (element: HTMLElement) => core.init(element, null, { renderer: 'svg' }) };
  }, (error: unknown) => {
    // Let a later chart try again.
    loading = null;
    throw error;
  });
  return loading;
}

/** How charts get ECharts: {@link loadCharts}, or a stand-in in specs. */
export const CHART_ENGINE = new InjectionToken<() => Promise<ChartEngine>>('CHART_ENGINE', {
  providedIn: 'root',
  factory: () => loadCharts,
});
