import { DEFAULT_HUD_COLORS } from '@shared/charts/hudColors';
import { ClipHud, drawClipHud } from './replayClipPicture';
import { FeedMedal } from './replayMedals';
import type { MedalPictures } from './replayMedalFeed';
import type { ReplayPlayer } from './replayFile';

describe('replayClipPicture', () => {
  const player = (id: number, name: string, team: number): ReplayPlayer => ({ id, name, team, xuid: null, lives: [] });
  const pose: FeedMedal['pose'] = { down: 0, drop: 0, icon: { opacity: 1, scale: 1 }, name: { opacity: 1, scale: 1 }, shine: { from: 0, width: 0.5, opacity: 0.5 } };
  const hud = (more: Partial<ClipHud> = {}): ClipHud => ({
    sides: [{ team: 0, name: 'Rampage', score: 2, players: [{ alive: true }, { alive: false }] }, { team: 1, name: 'Bombers', score: 1, players: [{ alive: true }] }],
    clock: '1:23', feed: [], medals: [], ...more,
  });
  const pictures: MedalPictures = { sheet: { size: 32, columns: 2, list: [] }, rows: 1, url: '' };
  /** A sheet of two pictures side by side, the second all green. */
  const sheet = () => {
    const canvas = document.createElement('canvas');
    [canvas.width, canvas.height] = [64, 32];
    const ctx = canvas.getContext('2d')!;
    ctx.fillStyle = '#00ff00';
    ctx.fillRect(32, 0, 32, 32);
    return canvas;
  };
  const drawn = (of: ClipHud, medals: Parameters<typeof drawClipHud>[5] = null) => {
    const canvas = document.createElement('canvas');
    [canvas.width, canvas.height] = [1920, 1080];
    const ctx = canvas.getContext('2d', { willReadFrequently: true })!;
    const texts: string[] = [];
    const write = ctx.fillText.bind(ctx);
    spyOn(ctx, 'fillText').and.callFake((text: string, x: number, y: number) => { texts.push(text); write(text, x, y); });
    drawClipHud(ctx, 1920, 1080, of, DEFAULT_HUD_COLORS, medals);
    /** How much of a stretch of the picture has something on it. */
    const covered = (x: number, y: number, w: number, h: number) => ctx.getImageData(x, y, w, h).data.filter((value, i) => i % 4 === 3 && value > 0).length / (w * h);
    return { ctx, texts, covered };
  };

  it('has the score, the clock and who lives at the top, and nothing in the middle of the picture', () => {
    const { texts, covered, ctx } = drawn(hud());
    expect(texts).toEqual(['1:23', 'RAMPAGE', '2', 'BOMBERS', '1']);
    expect(covered(900, 20, 120, 40)).toBe(1);
    expect(covered(500, 300, 900, 600)).toBe(0);
    // Left as it was found
    expect([ctx.globalAlpha, ctx.shadowBlur]).toEqual([1, 0]);
  });

  it('has the last kills at the top right', () => {
    const [ana, bo] = [player(0, 'Ana', 0), player(1, 'Bo', 1)];
    const { texts, covered } = drawn(hud({ feed: [{ tick: 2, killer: ana, victim: bo, weapon: 'Gravity Hammer' }, { tick: 1, killer: null, victim: null, weapon: null }] }));
    expect(texts.slice(5)).toEqual(['Ana', ' killed ', 'Bo', ' · Gravity Hammer', 'A player', ' died']);
    expect(covered(1800, 20, 60, 20)).toBeGreaterThan(0.9);
  });

  it('has the medals where the game has them, each its own picture beside its name', () => {
    const medals = [{ key: 'a', medal: 1, name: 'Double Kill', column: 1, row: 0, pose }];
    const { texts, ctx } = drawn(hud({ medals }), { pictures, image: sheet() });
    expect(texts.at(-1)).toBe('DOUBLE KILL');
    // Its picture's middle: 520 and half of 105 units left of the middle of a screen 2160 high, 1038 down
    const at = [960 - (520 + 105 / 2) / 2, 1038 / 2].map(Math.round);
    expect([...ctx.getImageData(at[0], at[1], 1, 1).data]).toEqual([0, 255, 0, 255]);
    // Without the pictures there is nothing to show of them
    expect(drawn(hud({ medals })).texts).not.toContain('DOUBLE KILL');
  });
});
