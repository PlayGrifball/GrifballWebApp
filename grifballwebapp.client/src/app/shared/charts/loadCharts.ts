import { InjectionToken } from '@angular/core';
import type { ECharts } from 'echarts/core';

/** What a chart needs of ECharts: making a chart in an element. */
export type ChartEngine = {
  init(element: HTMLElement): ECharts;
};

/** ECharts' modules, as the loader imports them. */
export type ChartModules = [
  typeof import('echarts/core'),
  typeof import('echarts/charts'),
  typeof import('echarts/components'),
  typeof import('echarts/features'),
  typeof import('echarts/renderers'),
];

/** Imports ECharts' modules: their own chunk, so only pages with a chart pay for them. */
const importModules = (): Promise<ChartModules> => Promise.all([
  import('echarts/core'),
  import('echarts/charts'),
  import('echarts/components'),
  import('echarts/features'),
  import('echarts/renderers'),
]);

/**
 * A loader of ECharts with the chart types and parts the site's charts use, drawing in SVG: it loads once, and again
 * after a load that failed (a chunk gone after a deploy), so a later chart can try.
 */
export function createChartLoader(load: () => Promise<ChartModules> = importModules): () => Promise<ChartEngine> {
  let loading: Promise<ChartEngine> | null = null;
  return () => {
    loading ??= load().then(([core, charts, components, features, renderers]) => {
      core.use([
        charts.LineChart, charts.BarChart, charts.ScatterChart, charts.PieChart, charts.RadarChart, charts.HeatmapChart,
        components.GridComponent, components.TooltipComponent, components.LegendComponent, components.RadarComponent,
        components.CalendarComponent, components.VisualMapComponent, components.MarkPointComponent,
        components.MarkLineComponent, components.DataZoomInsideComponent, components.AriaComponent,
        features.LabelLayout, features.UniversalTransition, renderers.SVGRenderer,
      ]);
      return { init: (element: HTMLElement) => core.init(element, null, { renderer: 'svg' }) };
    }, (error: unknown) => {
      loading = null;
      throw error;
    });
    return loading;
  };
}

/** The site's chart loader. */
export const loadCharts = createChartLoader();

/** How charts get ECharts: {@link loadCharts}, or a stand-in in specs. */
export const CHART_ENGINE = new InjectionToken<() => Promise<ChartEngine>>('CHART_ENGINE', {
  providedIn: 'root',
  factory: () => loadCharts,
});
