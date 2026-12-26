import { CameraShot, Triple } from './replayCamera';

/** A place for a clip's camera: where it is and what it looks at when the film is at `tick`. */
export interface ClipPoint { readonly tick: number, readonly shot: CameraShot }

/** Points nearer each other than this many ticks (a tenth of a second) are one: the later takes the other's place. */
export const pointsApart = 6;

/** The way a shot looks, a unit vector. */
const wayOf = ({ position, target }: CameraShot): Triple => {
  const way = target.map((v, i) => v - position[i]), length = Math.hypot(...way) || 1;
  return [way[0] / length, way[1] / length, way[2] / length];
};

/** The points with one more, in the film's order. */
export function withPoint(points: readonly ClipPoint[], point: ClipPoint): ClipPoint[] {
  return [...points.filter(({ tick }) => Math.abs(tick - point.tick) >= pointsApart), point].sort((a, b) => a.tick - b.tick);
}

/**
 * Between two of the values at `at` and the next: a curve through all of them that has one speed on both sides of each, so the
 * camera glides past a point and does not turn a corner there. It sets out and arrives as fast as the first and last stretch are.
 */
function curved(times: readonly number[], values: readonly Triple[], at: number, share: number): Triple {
  const speed = (i: number, k: number) => {
    const [a, b] = [Math.max(0, i - 1), Math.min(times.length - 1, i + 1)];
    return (values[b][k] - values[a][k]) / (times[b] - times[a]);
  };
  const span = times[at + 1] - times[at], [s2, s3] = [share * share, share * share * share];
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
  const way = curved(times, points.map(({ shot }) => wayOf(shot)), at, share);
  return { position, target: [position[0] + way[0], position[1] + way[1], position[2] + way[2]] };
}
