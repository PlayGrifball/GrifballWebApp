import { actsOf } from './replayActs';
import { MotionTrack } from './replayMotion';

describe('actsOf', () => {
  /** A track of so many points, 3 ticks apart from tick 600, going ahead at the speeds given by the point. */
  const track = (points: number, speed: (i: number) => number, over: Partial<MotionTrack> = {}): MotionTrack => {
    const zeros = new Float64Array(points);
    return { from: 600, step: 3, x: zeros, y: zeros, body: zeros, ahead: zeros.map((_, i) => speed(i)), left: zeros, sprint: zeros, thrown: zeros, moving: zeros, flights: [], ...over };
  };
  const told = (of: MotionTrack, thrusts: number[] = []) => actsOf(of, thrusts, 60).map(({ tick, act }) => `${tick} ${act}`);

  it('tells of one who stands, runs and stops, whose feet settle before they stand', () => {
    expect(told(track(100, i => (i >= 20 && i < 40 ? 6 : 0)))).toEqual(['600 still', '660 move', '720 settle', '768 still']);
  });

  it('goes on as it was between the speeds that start and stop one, and through a moment\'s doubt', () => {
    expect(told(track(60, i => (i < 20 ? 0 : 0.5)))).toEqual(['600 still']);
    expect(told(track(60, i => (i < 20 ? 6 : 0.5)))).toEqual(['600 move']);
    // One point of a stop in a run is none
    expect(told(track(60, i => (i === 30 ? 0 : 6)))).toEqual(['600 move']);
  });

  it('tells of a sprint, a throw, a flight and a thrust, the last over all others', () => {
    const points = 100;
    const within = (from: number, to: number) => new Float64Array(points).map((_, i) => Number(i >= from && i < to));
    const acts = told(track(points, () => 6, { sprint: within(10, 20), thrown: within(20, 30), flights: [{ from: 690, to: 750, peak: 1 }] }), [735]);
    expect(acts).toEqual(['600 move', '630 sprint', '660 thrown', '690 air', '735 thrust', '771 move']);
  });

  it('settles only as long as they stand', () => {
    expect(told(track(100, i => (i >= 20 && i < 30 ? 0 : 6)))).toEqual(['600 move', '660 settle', '690 move']);
  });
});
