import { axis, chartNumber, escapeHtml, fade, themeOption } from './chartTheme';
import { DEFAULT_HUD_COLORS } from './hudColors';

describe('chartTheme', () => {
  const colors = DEFAULT_HUD_COLORS;

  it('starts every chart from the theme: palette, font, tooltip and legend', () => {
    const option = themeOption(colors);
    expect((option.color as string[])[0]).toBe(colors.accent);
    expect(option.textStyle).toEqual(jasmine.objectContaining({ fontFamily: colors.font, color: colors.text }));
    expect(option.tooltip).toEqual(jasmine.objectContaining({ borderColor: colors.accent }));
    expect(option.legend).toEqual(jasmine.objectContaining({ textStyle: jasmine.objectContaining({ color: colors.text }) }));
  });

  it('makes axes in the theme, merging the chart\'s own label settings rather than replacing them', () => {
    const made = axis(colors, { type: 'category', axisLabel: { color: colors.text } });
    expect(made.type).toBe('category');
    expect(made.axisLabel).toEqual(jasmine.objectContaining({ color: colors.text, fontFamily: colors.font, fontSize: 14 }));
    expect(made.splitLine).toEqual({ lineStyle: { color: colors.hairline } });
  });

  it('fades a color from the given opacity to none', () => {
    const gradient = fade('#000000', 0.5);
    expect(gradient.colorStops).toEqual([{ offset: 0, color: 'rgba(0, 0, 0, 0.5)' }, { offset: 1, color: 'rgba(0, 0, 0, 0)' }]);
  });

  it('labels whole numbers as they are and others to two places', () => {
    expect(chartNumber(1200)).toBe('1,200');
    expect(chartNumber(1.236)).toBe('1.24');
  });

  it('escapes a name for a tooltip\'s HTML', () => {
    expect(escapeHtml(`<b>Tom & "Jerry"'s</b>`)).toBe('&lt;b&gt;Tom &amp; &quot;Jerry&quot;&#39;s&lt;/b&gt;');
  });
});
