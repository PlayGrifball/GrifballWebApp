import { PadState, readPad } from './replayGamepad';

/** A gamepad with these buttons down (a value for how far) and its sticks there. */
const pad = (down: Record<number, number>, axes = [0, 0, 0, 0]): PadState => ({
  axes,
  buttons: Array.from({ length: 17 }, (_, i) => ({ pressed: (down[i] ?? 0) > 0.5, value: down[i] ?? 0 })),
});

describe('readPad', () => {
  it('asks once for each press, however long it is held', () => {
    const before = new Set<number>();
    expect(readPad(pad({ 0: 1, 15: 1 }), before).commands).toEqual(['play', 'nextEvent']);
    expect(readPad(pad({ 0: 1 }), before).commands).toEqual([]);
    expect(readPad(pad({ 0: 1, 15: 1 }), before).commands).toEqual(['nextEvent']);
  });

  it('flies with the left stick and the triggers, and looks with the right stick, past a dead zone', () => {
    const read = readPad(pad({ 7: 1, 10: 1 }, [1, -1, 0.1, 1]), new Set());
    expect(read.fly).toEqual([1, 1, 1]);
    expect(read.look).toEqual([0, 1]);
    expect(read.fast).toBeTrue();
    expect(readPad(pad({ 6: 1 }, [0.1, 0.1, 0, 0]), new Set()).fly).toEqual([0, -1, 0]);
  });

  it('reads a pad with fewer buttons and sticks as at rest', () => {
    expect(readPad({ axes: [], buttons: [] }, new Set([0]))).toEqual({ fly: [0, 0, 0], look: [0, 0], fast: false, commands: [] });
  });
});
