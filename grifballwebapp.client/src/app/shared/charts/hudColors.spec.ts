import { DEFAULT_HUD_COLORS, readHudColors, seriesPalette, withAlpha } from './hudColors';

describe('hudColors', () => {
  describe('readHudColors', () => {
    let element: HTMLDivElement;

    beforeEach(() => {
      element = document.createElement('div');
      document.body.appendChild(element);
    });
    afterEach(() => element.remove());

    it('reads the HUD tokens where the element is, so a chart follows the theme around it', () => {
      element.style.setProperty('--hud-accent', '#7CCBFF');
      element.style.setProperty('--hud-surface-container', '#0E2438');
      element.style.setProperty('--hud-font-mono', 'monospace');
      const colors = readHudColors(element);
      expect(colors.accent).toBe('#7CCBFF');
      expect(colors.surface).toBe('#0E2438');
      expect(colors.mono).toBe('monospace');
    });

    it('falls back to the default theme for a token the page doesn\'t set', () => {
      element.style.setProperty('--hud-accent', '');
      const colors = readHudColors(element);
      expect(colors.gold).toBe(getComputedStyle(element).getPropertyValue('--hud-gold').trim() || DEFAULT_HUD_COLORS.gold);
      expect(colors.accent).not.toBe('');
    });
  });

  describe('seriesPalette', () => {
    it('starts with the accent, then the HUD\'s other colors', () => {
      const palette = seriesPalette(DEFAULT_HUD_COLORS);
      expect(palette.slice(0, 5)).toEqual(['#E8922D', '#4C8DFF', '#E6C15A', '#46A758', '#E5484D']);
    });

    it('gives a color once when the accent is one of the others (the 2008 era\'s red)', () => {
      const palette = seriesPalette({ ...DEFAULT_HUD_COLORS, accent: '#e5484d' });
      expect(palette.filter(c => c.toLowerCase() === '#e5484d')).toHaveSize(1);
      expect(palette[0]).toBe('#e5484d');
    });
  });

  describe('withAlpha', () => {
    it('turns a long or short hex color into rgba', () => {
      expect(withAlpha('#E8922D', 0.5)).toBe('rgba(232, 146, 45, 0.5)');
      expect(withAlpha('#fff', 0.1)).toBe('rgba(255, 255, 255, 0.1)');
    });

    it('replaces the alpha of an rgb or rgba color', () => {
      expect(withAlpha('rgb(1, 2, 3)', 0.2)).toBe('rgba(1, 2, 3, 0.2)');
      expect(withAlpha('rgba(20, 25, 35, 0.88)', 0.3)).toBe('rgba(20, 25, 35, 0.3)');
    });

    it('leaves a color it can\'t read as it is', () => {
      expect(withAlpha('color-mix(in srgb, red 50%, blue)', 0.5)).toBe('color-mix(in srgb, red 50%, blue)');
    });
  });
});
