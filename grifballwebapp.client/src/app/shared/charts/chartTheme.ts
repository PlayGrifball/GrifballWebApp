import type { EChartsOption, LegendComponentOption, XAXisComponentOption, YAXisComponentOption } from 'echarts';
import { HudColors, seriesPalette, withAlpha } from './hudColors';

/** What every chart starts from: the theme's palette, fonts, tooltip, legend and grid. A chart's own option goes on top. */
export function themeOption(colors: HudColors): EChartsOption {
  return {
    color: seriesPalette(colors),
    backgroundColor: 'transparent',
    textStyle: { fontFamily: colors.font, color: colors.text },
    animationDuration: 700,
    animationEasing: 'cubicOut',
    tooltip: {
      backgroundColor: withAlpha(colors.surface, 0.97),
      borderColor: colors.accent,
      borderWidth: 1,
      padding: [8, 12],
      textStyle: { color: colors.text, fontFamily: colors.font, fontSize: 15 },
      extraCssText: 'border-radius:0;box-shadow:0 0 18px rgba(0,0,0,.5)',
    },
    legend: legend(colors),
    grid: { left: 8, right: 16, top: 44, bottom: 8, containLabel: true },
  };
}

type AxisOption = XAXisComponentOption & YAXisComponentOption;

/**
 * A legend in the theme, at the top, `extra` on top. A chart that changes the legend's type (a scrolling one) gets a new
 * legend in place of the theme's, so it gives all of this again rather than only the change.
 */
export function legend(colors: HudColors, extra: LegendComponentOption = {}): LegendComponentOption {
  return {
    textStyle: { color: colors.text, fontFamily: colors.font, fontSize: 15 },
    pageTextStyle: { color: colors.muted },
    icon: 'rect',
    itemWidth: 14,
    itemHeight: 4,
    top: 0,
    ...extra,
  };
}

/**
 * An axis in the theme: muted labels, hairline grid lines, no ticks; `extra` on top (its axisLabel merged, not replaced).
 * Its labels stand 12px off the axis, so the y axis' lowest and the x axis' first never meet at the corner.
 */
export function axis(colors: HudColors, extra: AxisOption): AxisOption {
  const label = { color: colors.muted, fontFamily: colors.font, fontSize: 14, margin: 12 };
  return {
    axisLine: { lineStyle: { color: colors.border } },
    axisTick: { show: false },
    splitLine: { lineStyle: { color: colors.hairline } },
    nameTextStyle: { color: colors.muted, fontFamily: colors.font, fontSize: 14 },
    ...extra,
    axisLabel: { ...label, ...extra.axisLabel },
  } as AxisOption;
}

/** A vertical fade from `color` to transparent, for the area under a line. */
export function fade(color: string, from = 0.35): { type: 'linear'; x: number; y: number; x2: number; y2: number; colorStops: { offset: number; color: string }[] } {
  return { type: 'linear', x: 0, y: 0, x2: 0, y2: 1, colorStops: [{ offset: 0, color: withAlpha(color, from) }, { offset: 1, color: withAlpha(color, 0) }] };
}

/** A number as charts label it: whole numbers as they are, others to two places. */
export function chartNumber(value: number): string {
  return Number.isInteger(value) ? value.toLocaleString('en-US') : value.toFixed(2);
}

/** Text as it may go in a tooltip's HTML (a gamertag or team name is anyone's to choose). */
export function escapeHtml(text: string): string {
  return text.replace(/[&<>"']/g, c => ({ '&': '&amp;', '<': '&lt;', '>': '&gt;', '"': '&quot;', "'": '&#39;' })[c]!);
}
