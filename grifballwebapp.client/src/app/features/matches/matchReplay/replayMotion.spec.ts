import { ReplayLife } from './replayFile';
import { along, eased, flightsOf, motionAt, motionTrack, smoothed, strayFeet } from './replayMotion';

/** A life sampled every three ticks from tick 60, `at` giving feet along x and y, the height and the aim at a second of it. */
function life(seconds: number, at: (second: number) => { x: number, y?: number, above?: number, yaw?: number }, aims = true): ReplayLife {
  const t = Float64Array.from({ length: seconds * 20 + 1 }, (_, i) => 60 + i * 3);
  const places = [...t].map(tick => at((tick - 60) / 60));
  const column = (read: (place: ReturnType<typeof at>) => number) => Float64Array.from(places, place => read(place));
  return {
    player: 0, t, x: column(p => p.x), y: column(p => p.y ?? 0), z: null, pitch: null, walked: new Float64Array(t.length),
    above: column(p => p.above ?? 0), yaw: aims ? column(p => p.yaw ?? 0) : null,
  };
}
/** The film's own steps: 0.138 feet. */
const stepped = (feet: number) => Math.round(feet / 0.138) * 0.138;
const meters = 0.3048;

describe('motionTrack', () => {
  it('gives a runner one speed though the film\'s places come in steps', () => {
    const track = motionTrack(life(3, s => ({ x: stepped(20 * s) })), 60, meters);

    for (let tick = 90; tick <= 210; tick += 1) {
      const now = motionAt(track, tick, 60);
      expect(Math.abs(now.speed - 6.1)).withContext(`tick ${tick}`).toBeLessThan(0.25);
      expect(Math.abs(now.direction)).toBeLessThan(1);
      expect(Math.abs(now.x - (tick - 60) / 3)).withContext(`place at ${tick}`).toBeLessThan(0.1);
    }
  });

  it('neither lags behind a change nor strays from where the film has them', () => {
    // Standing, then off at 40 ft/s: the smoothing is the same on both sides of the start
    const start = life(2, s => ({ x: Math.max(0, s - 1) * 40 }));
    const track = motionTrack(start, 60, meters);

    start.x.forEach((x, i) => expect(Math.abs(track.x[i] - x)).toBeLessThanOrEqual(strayFeet + 1e-9));
    expect(motionAt(track, 120, 60).speed).toBeGreaterThan(3);
    expect(motionAt(track, 102, 60).speed).toBeLessThan(0.2);
    expect(motionAt(track, 138, 60).speed).toBeCloseTo(40 * meters, 0);
  });

  it('tells the way they go from the way the lower body faces, which turns after the aim without a jump over the half turn', () => {
    // Aiming past the half turn while going to +y
    const track = motionTrack(life(2, s => ({ x: 0, y: 20 * s, yaw: s < 1 ? 3 : -3 })), 60, meters);

    expect(motionAt(track, 90, 60).direction).toBeCloseTo(((Math.PI / 2 - 3) * 180) / Math.PI, 0);
    const turns = Array.from({ length: 60 }, (_, i) => along(track, track.body, 90 + i) - along(track, track.body, 89 + i));
    expect(Math.max(...turns.map(Math.abs))).toBeLessThan(0.05);
    expect(along(track, track.body, 170)).toBeCloseTo(2 * Math.PI - 3, 2);
  });

  it('has a life without an aim face the way it goes', () => {
    const now = motionAt(motionTrack(life(2, s => ({ x: 0, y: -20 * s }), false), 60, meters), 120, 60);

    expect(now.body).toBeCloseTo(-Math.PI / 2, 3);
    expect(now.direction).toBeCloseTo(0, 3);
  });

  it('eases a run into a sprint, and a standing player into moving', () => {
    const track = motionTrack(life(2, s => ({ x: s < 1 ? 0 : (s - 1) * 30 })), 60, meters);
    const [before, during, after] = [96, 121, 150].map(tick => motionAt(track, tick, 60));

    expect([before.sprint, before.moving, before.thrown]).toEqual([0, 0, 0]);
    expect(during.moving).toBeGreaterThan(during.sprint);
    expect([after.sprint, after.moving]).toEqual([1, 1]);
  });
});

describe('flightsOf', () => {
  const jump = (s: number) => ({ x: 0, above: s > 0.5 && s < 1.5 ? 28 * (s - 0.5) * (1.5 - s) : 0 });

  it('finds a jump from the floor to the floor, and no step up', () => {
    const [flight, ...more] = flightsOf(life(2, jump), meters);

    expect(more).toEqual([]);
    expect(flight.peak).toBeCloseTo(7 * meters, 2);
    expect([flight.from, flight.to]).toEqual([90, 150]);
    expect(flightsOf(life(2, s => ({ x: 0, above: s > 0.5 && s < 0.7 ? 1 : 0 })), meters)).toEqual([]);
  });

  it('takes a life that begins or ends in the air as having flown before, or flying on', () => {
    const [falls] = flightsOf(life(1, s => ({ x: 0, above: Math.max(0, 10 - 20 * s) })), meters);
    const [dies] = flightsOf(life(1, s => ({ x: 0, above: Math.max(0, 20 * s - 10) })), meters);

    expect(falls.from).toBeLessThan(60);
    expect(dies.to).toBeGreaterThan(120);
  });

  it('goes through the air by how far the flight is, and tells of the landing for a moment', () => {
    const track = motionTrack(life(3, jump), 60, meters);

    expect(motionAt(track, 88, 60)).toEqual(jasmine.objectContaining({ air: null, landed: null }));
    expect(motionAt(track, 120, 60).air).toEqual({ weight: 1, through: 0.5 });
    expect(motionAt(track, 92, 60).air!.weight).toBeLessThan(0.5);
    const landed = motionAt(track, 156, 60);
    expect(landed.air).toBeNull();
    expect(landed.landed!.since).toBeCloseTo(0.1, 6);
    expect(motionAt(track, 200, 60).landed).toBeNull();
  });
});

describe('smoothed and eased', () => {
  it('keep a straight line straight to its very ends, and a constant as it is', () => {
    const line = Array.from({ length: 12 }, (_, i) => i * 2);
    smoothed(line, 1.5).forEach((value, i) => expect(value).toBeCloseTo(line[i], 9));
    expect([...smoothed([3, 3, 3], 2)]).toEqual([3, 3, 3]);
    expect([eased(-1, 0, 2), eased(1, 0, 2), eased(3, 0, 2)]).toEqual([0, 0.5, 1]);
  });
});
