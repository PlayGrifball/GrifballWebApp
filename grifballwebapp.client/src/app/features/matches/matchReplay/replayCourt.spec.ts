import { DEFAULT_HUD_COLORS } from '@shared/charts/hudColors';
import { courtAspect, courtPadding, drawCourt, fitCourt, markerRadius, namesFromScale, teamColor, toCanvas } from './replayCourt';
import { readReplay } from './replayFile';
import { sampleReplayFile } from './replayFile.testing';

describe('replayCourt', () => {
  const replay = readReplay(sampleReplayFile());
  const colors = DEFAULT_HUD_COLORS;

  /** A real canvas context, with its text and circles spied on. */
  function context() {
    const ctx = document.createElement('canvas').getContext('2d')!;
    spyOn(ctx, 'fillText').and.callThrough();
    spyOn(ctx, 'arc').and.callThrough();
    spyOn(ctx, 'lineTo').and.callThrough();
    return ctx;
  }
  const names = (ctx: CanvasRenderingContext2D) => (ctx.fillText as jasmine.Spy).calls.allArgs().map(args => args[0] as string);

  it('keeps the court\'s shape, and fits it in the canvas, centered, with room around it', () => {
    expect(courtAspect(replay)).toBeCloseTo(300 / 220, 5);
    const view = fitCourt(replay, 1000, 800);
    // The court is 300 ft across: the width decides the scale
    expect(view.scale).toBeCloseTo((1000 - 2 * courtPadding) / 300, 5);
    expect(toCanvas(view, 0, 0)).toEqual([500, 400]);
    // +y is up the page
    expect(toCanvas(view, 0, 10)[1]).toBeLessThan(400);
    expect(toCanvas(view, -150, 0)[0]).toBeCloseTo(courtPadding, 5);
  });

  it('falls back to a 4:3 court for a film with no height to it, and never scales to nothing', () => {
    const file = sampleReplayFile({ bounds: [0, 5, 0, 10, 5, 0] });
    expect(courtAspect(readReplay(file))).toBeCloseTo(4 / 3, 5);
    expect(fitCourt(readReplay(file), 10, 10).scale).toBeGreaterThan(0);
  });

  it('colors the first team blue, the second red, as the court\'s scoreboard has them, and anyone else muted', () => {
    expect([teamColor(colors, 0), teamColor(colors, 1), teamColor(colors, null)]).toEqual([colors.blue, colors.red, colors.muted]);
  });

  it('keeps a marker between a size that can be seen and one that does not crowd the court', () => {
    expect(markerRadius({ scale: 0.5, originX: 0, originY: 0 })).toBe(6);
    expect(markerRadius({ scale: 3, originX: 0, originY: 0 })).toBeCloseTo(9.6, 5);
    expect(markerRadius({ scale: 20, originX: 0, originY: 0 })).toBe(13);
  });

  it('draws everyone alive with their name, and a trail behind who has moved', () => {
    const ctx = context();
    drawCourt(ctx, 1000, 800, replay, 1000, colors, { names: true, trails: true, selected: null });
    expect(names(ctx)).toEqual(['Ana', 'Bo']);
    expect(ctx.lineTo).toHaveBeenCalled();
  });

  it('ends a trail where the life began', () => {
    // Bo's second life began at tick 1500: ten ticks on there is no second of path behind him
    const early = context();
    drawCourt(early, 1000, 800, replay, 1510, colors, { names: false, trails: true, selected: null });
    const later = context();
    drawCourt(later, 1000, 800, replay, 1700, colors, { names: false, trails: true, selected: null });
    expect((early.lineTo as jasmine.Spy).calls.count()).toBeLessThan((later.lineTo as jasmine.Spy).calls.count());
  });

  it('draws no names or trails when they are turned off, but the picked player\'s name always', () => {
    const ctx = context();
    drawCourt(ctx, 1000, 800, replay, 1000, colors, { names: false, trails: false, selected: null });
    expect(names(ctx)).toEqual([]);
    expect(ctx.lineTo).toHaveBeenCalledTimes(1);

    const picked = context();
    drawCourt(picked, 1000, 800, replay, 1000, colors, { names: false, trails: false, selected: 1 });
    expect(names(picked)).toEqual(['Bo']);
  });

  it('on a small court names only who has the ball, so the names do not run into each other', () => {
    const ctx = context();
    const width = 300 * (namesFromScale - 0.5) + 2 * courtPadding;
    drawCourt(ctx, width, 800, replay, 1000, colors, { names: true, trails: false, selected: null });
    expect(names(ctx)).toEqual(['Ana']);
  });

  it('tints each team\'s end its color, or neither when the film does not tell whose is which', () => {
    const fills = (lowEnd: number | null) => {
      const ctx = context();
      const fillRect = spyOn(ctx, 'fillRect').and.callThrough();
      drawCourt(ctx, 1000, 800, { ...replay, lowEnd }, 700, colors, { names: false, trails: false, selected: null });
      return fillRect.calls.count();
    };
    expect([fills(0), fills(1), fills(null)]).toEqual([2, 2, 0]);
  });

  it('draws each team\'s goal and where the ball starts when the court is known', () => {
    const plain = context();
    drawCourt(plain, 1000, 800, replay, 700, colors, { names: false, trails: false, selected: null });
    const marked = context();
    drawCourt(marked, 1000, 800, replay, 700, colors, { names: false, trails: false, selected: null },
      { goals: [{ team: 0, x: -140, y: 0, z: 499.8, radius: 5 }, { team: 1, x: 140, y: 0, z: 499.8, radius: 5 }], ball: { x: 0, y: 0, z: 499.8 }, spawns: [] });
    const goalsOnly = context();
    drawCourt(goalsOnly, 1000, 800, replay, 700, colors, { names: false, trails: false, selected: null }, { goals: [{ team: 0, x: -140, y: 0, z: 499.8, radius: 5 }], ball: null, spawns: [] });
    const arcs = (ctx: CanvasRenderingContext2D) => (ctx.arc as jasmine.Spy).calls.count();

    // Two goals and the ball's start; then one goal and no start
    expect(arcs(marked)).toBe(arcs(plain) + 3);
    expect(arcs(goalsOnly)).toBe(arcs(plain) + 1);
  });

  it('marks a death where it happened for a few seconds, and draws the loose ball', () => {
    const before = context();
    drawCourt(before, 1000, 800, replay, 1190, colors, { names: false, trails: false, selected: null });
    const after = context();
    drawCourt(after, 1000, 800, replay, 1210, colors, { names: false, trails: false, selected: null });
    // The death's cross is two more strokes (four line ends)
    expect((after.lineTo as jasmine.Spy).calls.count()).toBe((before.lineTo as jasmine.Spy).calls.count() + 2);

    const loose = context();
    drawCourt(loose, 1000, 800, replay, 1500, colors, { names: false, trails: false, selected: null });
    const carried = context();
    drawCourt(carried, 1000, 800, replay, 1000, colors, { names: false, trails: false, selected: null });
    // At 1500: the center circle, the ball, Ana (aim and body) and Bo (body). At 1000: no loose ball, but the carrier's ring
    expect((loose.arc as jasmine.Spy).calls.count()).toBe(5);
    expect((carried.arc as jasmine.Spy).calls.count()).toBe(5);
  });
});
