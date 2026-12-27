import { CameraShot, Triple } from './replayCamera';

/** A place for a clip's camera: where it is and what it looks at when the film is at `tick`. */
export interface ClipPoint { readonly tick: number, readonly shot: CameraShot }

/** Points nearer each other than this many ticks (a tenth of a second) are one: the later takes the other's place. */
export const pointsApart = 6;

/** Looking straighter up or down than this (the level part of a unit vector), a shot has no turn of its own. */
const upright = 1e-3;

/**
 * Where each point looks, as its turn about the upright and its tilt, in radians, and how much it sees. By angle, so that between two that look
 * opposite ways the camera turns past what is between them: the short way round from each to the next.
 */
function looks(points: readonly ClipPoint[]): Triple[] {
  let turn: number | null = null;
  const made = points.map(({ shot: { position, target, view } }): [number | null, number, number] => {
    const [x, y, z] = target.map((v, i) => v - position[i]), level = Math.hypot(x, z);
    if (level > upright * Math.hypot(level, y)) {
      const to = Math.atan2(x, z);
      turn = turn === null ? to : turn + Math.atan2(Math.sin(to - turn), Math.cos(to - turn));
    }
    return [turn, Math.atan2(y, level), view ?? 0];
  });
  // Those before the first that has a turn take that one
  const first = made.find(([to]) => to !== null)?.[0] ?? 0;
  return made.map(([to, tilt, view]) => [to ?? first, tilt, view]);
}

/** The points with one more, in the film's order. */
export function withPoint(points: readonly ClipPoint[], point: ClipPoint): ClipPoint[] {
  return [...points.filter(({ tick }) => Math.abs(tick - point.tick) >= pointsApart), point].sort((a, b) => a.tick - b.tick);
}

/** How fast a value goes at a point, between a stretch at one speed and a stretch at another: never so fast that it would run past either's ends, and still where it turns back or stands. */
function passing(before: number, after: number, lasted: number, lasts: number): number {
  if (before * after <= 0) return 0;
  return (3 * (lasted + lasts)) / ((2 * lasts + lasted) / before + (lasts + 2 * lasted) / after);
}

/**
 * Between two of the values at `at` and the next: a curve through all of them that has one speed on both sides of each, so the camera glides past a
 * point and does not turn a corner there, and that stays between the two: it stands where both are the same, and is under neither.
 */
function curved(times: readonly number[], values: readonly Triple[], at: number, share: number): Triple {
  const lasts = (i: number) => times[i + 1] - times[i];
  const pace = (i: number, k: number) => (values[i + 1][k] - values[i][k]) / lasts(i);
  const speed = (i: number, k: number) => {
    if (i === 0) return pace(0, k);
    if (i === times.length - 1) return pace(i - 1, k);
    return passing(pace(i - 1, k), pace(i, k), lasts(i - 1), lasts(i));
  };
  const span = lasts(at), [s2, s3] = [share * share, share * share * share];
  return [0, 1, 2].map(k => (2 * s3 - 3 * s2 + 1) * values[at][k] + (s3 - 2 * s2 + share) * span * speed(at, k)
    + (3 * s2 - 2 * s3) * values[at + 1][k] + (s3 - s2) * span * speed(at + 1, k)) as Triple;
}

/** Where a clip's camera is at a moment, on its way through the points (in the film's order); before the first and after the last it stands there. Null without any. */
export function shotAt(points: readonly ClipPoint[], tick: number): CameraShot | null {
  if (points.length === 0) return null;
  const last = points.length - 1;
  if (tick <= points[0].tick) return points[0].shot;
  if (tick >= points[last].tick) return points[last].shot;
  const next = points.findIndex(point => point.tick > tick), at = next - 1;
  const times = points.map(point => point.tick), share = (tick - times[at]) / (times[next] - times[at]);
  const position = curved(times, points.map(({ shot }) => shot.position), at, share);
  const [turn, tilt, view] = curved(times, looks(points), at, share), level = Math.cos(tilt);
  const target: Triple = [position[0] + Math.sin(turn) * level, position[1] + Math.sin(tilt), position[2] + Math.cos(turn) * level];
  return points[at].shot.view && points[next].shot.view ? { position, target, view } : { position, target };
}
