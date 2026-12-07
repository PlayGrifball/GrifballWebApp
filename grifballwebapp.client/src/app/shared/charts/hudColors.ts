/**
 * The site's theme as a chart needs it: the HUD tokens (styles/_hud-tokens.scss) read from the page, so a chart is
 * drawn in whatever theme the visitor picked (an era preset, their own primary color). Charts can't use CSS variables
 * themselves (ECharts writes plain colors into its SVG), so they read them here and redraw when the theme changes.
 */
export type HudColors = {
  readonly text: string;
  readonly heading: string;
  readonly muted: string;
  readonly border: string;
  readonly hairline: string;
  readonly surface: string;
  readonly accent: string;
  readonly gold: string;
  readonly red: string;
  readonly redText: string;
  readonly blue: string;
  readonly blueText: string;
  readonly green: string;
  readonly greenText: string;
  readonly font: string;
  readonly mono: string;
};

/** The default theme's values, for anything the page doesn't set (and for specs). */
export const DEFAULT_HUD_COLORS: HudColors = {
  text: '#EFECE6',
  heading: '#FFFDF8',
  muted: '#9AA2B2',
  border: '#2C3344',
  hairline: '#1E2432',
  surface: '#141923',
  accent: '#E8922D',
  gold: '#E6C15A',
  red: '#E5484D',
  redText: '#FF8A8E',
  blue: '#4C8DFF',
  blueText: '#8FC0FF',
  green: '#46A758',
  greenText: '#72E3AD',
  font: 'Rajdhani, system-ui, sans-serif',
  mono: "'Share Tech Mono', ui-monospace, monospace",
};

const TOKENS: Record<keyof HudColors, string> = {
  text: 'text',
  heading: 'heading',
  muted: 'muted',
  border: 'border',
  hairline: 'hairline',
  surface: 'surface-container',
  accent: 'accent',
  gold: 'gold',
  red: 'red',
  redText: 'red-text',
  blue: 'blue',
  blueText: 'blue-text',
  green: 'green',
  greenText: 'green-text',
  font: 'font',
  mono: 'font-mono',
};

/** The HUD tokens as they apply to `element` (its theme), each falling back to the default theme's. */
export function readHudColors(element: Element): HudColors {
  const style = getComputedStyle(element);
  const colors = {} as Record<keyof HudColors, string>;
  for (const key of Object.keys(TOKENS) as (keyof HudColors)[])
    colors[key] = style.getPropertyValue(`--hud-${TOKENS[key]}`).trim() || DEFAULT_HUD_COLORS[key];
  return colors;
}

/**
 * The colors a chart gives its series in turn: the accent first, then the HUD's blue, gold, green and red. A theme
 * whose accent is one of those (the 2008 era's red) gets it once.
 */
export function seriesPalette(colors: HudColors): string[] {
  const all = [colors.accent, colors.blue, colors.gold, colors.green, colors.red, colors.greenText, colors.blueText, colors.redText];
  const seen = new Set<string>();
  return all.filter(color => {
    const key = color.toLowerCase();
    if (seen.has(key)) return false;
    seen.add(key);
    return true;
  });
}

/** `color` at `alpha` opacity: a hex color (#rgb or #rrggbb) or rgb()/rgba(); anything else as it is. */
export function withAlpha(color: string, alpha: number): string {
  const rgb = toRgb(color.trim());
  return rgb ? `rgba(${rgb[0]}, ${rgb[1]}, ${rgb[2]}, ${alpha})` : color;
}

function toRgb(color: string): [number, number, number] | null {
  const hex = /^#([0-9a-f]{3}|[0-9a-f]{6})$/i.exec(color);
  if (hex) {
    const digits = hex[1].length === 3 ? [...hex[1]].map(d => d + d).join('') : hex[1];
    return [0, 2, 4].map(i => Number.parseInt(digits.slice(i, i + 2), 16)) as [number, number, number];
  }
  const rgb = /^rgba?\(\s*(\d+)[\s,]+(\d+)[\s,]+(\d+)/i.exec(color);
  return rgb ? [Number(rgb[1]), Number(rgb[2]), Number(rgb[3])] : null;
}
