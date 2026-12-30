/**
 * The ball while nobody has it: how it flies, bounces and rolls, and how it is turned, as the film has it (the decoder's `ball.loose`).
 * A file an older decoder wrote has only where each came to rest.
 */

/** A ball let go of, or put on its stand, in the replay file: columns hold a first value and then changes. */
export interface LooseBallFile {
  from: number,
  to?: number,
  /** Where it came to rest, in feet. */
  at: number[],
  /** Its way there: ticks, and steps of `units.position`. Straight between two entries; after the last it lies. */
  path?: { t: number[], x: number[], y: number[], z: number[] },
  /** How it was turned: ticks, and for each four numbers, a thousand times a quaternion's x, y, z and w. */
  turns?: { t: number[], q: number[] },
}

/** A quaternion: x, y, z and w. */
export type Turn = readonly [number, number, number, number];

/** The same, ready to read. */
export interface LooseBall {
  from: number,
  to: number,
  x: number,
  y: number,
  path: { t: Float64Array, x: Float64Array, y: Float64Array, z: Float64Array } | null,
  turns: { t: Float64Array, q: readonly number[] } | null,
}

/** Where a ball is at a moment, in feet; no height, and no turn, where the film does not say. */
export interface BallPlace { x: number, y: number, z: number | null, turn: Turn | null }

const sums = (column: readonly number[], unit = 1): Float64Array => {
  let sum = 0;
  return Float64Array.from(column, change => {
    sum += change;
    return sum * unit;
  });
};

/** Reads a loose ball of the file: `end` is the film's last tick, `unit` its feet a step. */
export function readLooseBall({ from, to, at, path, turns }: LooseBallFile, end: number, unit: number): LooseBall {
  return {
    from, to: to ?? end, x: at[0], y: at[1],
    path: path && path.t.length > 0 ? { t: sums(path.t), x: sums(path.x, unit), y: sums(path.y, unit), z: sums(path.z, unit) } : null,
    turns: turns && turns.t.length > 0 ? { t: sums(turns.t), q: turns.q } : null,
  };
}

/** The entry at or before a tick (the first one before all), and how far it is from there to the next. */
function between(t: Float64Array, tick: number): [number, number] {
  let [low, high] = [0, t.length - 1];
  while (low < high) {
    const middle = (low + high + 1) >> 1;
    if (t[middle] <= tick) low = middle;
    else high = middle - 1;
  }
  return low === t.length - 1 ? [low, 0] : [low, Math.max(0, (tick - t[low]) / (t[low + 1] - t[low]))];
}

const turnOf = (q: readonly number[], entry: number): Turn => [0, 1, 2, 3].map(k => q[entry * 4 + k] / 1000) as unknown as Turn;

/** The turn a share of the shorter way from one to another. */
function evenly(a: Turn, b: Turn, share: number): Turn {
  const along = a.reduce((sum, v, k) => sum + v * b[k], 0), angle = Math.acos(Math.min(1, Math.abs(along))), way = along < 0 ? -1 : 1;
  const [first, second] = angle < 1e-4 ? [1 - share, share] : [Math.sin((1 - share) * angle) / Math.sin(angle), Math.sin(share * angle) / Math.sin(angle)];
  const mixed = a.map((v, k) => v * first + b[k] * second * way), long = Math.hypot(...mixed) || 1;
  return mixed.map(v => v / long) as unknown as Turn;
}

/** Where a loose ball is at a tick. */
export function ballAt({ x, y, path, turns }: LooseBall, tick: number): BallPlace {
  if (!path) return { x, y, z: null, turn: null };
  const [i, share] = between(path.t, tick), next = Math.min(i + 1, path.t.length - 1);
  const [px, py, pz] = [path.x, path.y, path.z].map(column => column[i] + (column[next] - column[i]) * share);
  if (!turns) return { x: px, y: py, z: pz, turn: null };
  const [k, part] = between(turns.t, tick);
  return { x: px, y: py, z: pz, turn: part > 0 ? evenly(turnOf(turns.q, k), turnOf(turns.q, k + 1), part) : turnOf(turns.q, k) };
}

/**
 * What turns the ball's model as the film has the ball turned, as a quaternion in the scene's axes (the film's up is the scene's, its +y the scene's -z).
 * The model's file has it as it stands unturned in the game, whose x is the film's +y (gameSky.ts's sunInScene): a quarter turn from where the film's turns begin.
 */
export function ballTurn(turn: Turn | null): [number, number, number, number] {
  if (!turn) return [0, 0, 0, 1];
  const [x, y, z, w] = turn.map(v => v * Math.SQRT1_2);
  return [x - y, z - w, -(x + y), w + z];
}

/** How fast a loose ball goes at a tick, in feet a tick; null when the film does not say. */
export function ballSpeedAt({ path }: LooseBall, tick: number): number | null {
  if (!path) return null;
  const [i, share] = between(path.t, tick);
  if (tick < path.t[0] || i === path.t.length - 1) return 0;
  const [from, to] = share === 0 && i > 0 && tick === path.t[i] ? [i - 1, i] : [i, i + 1];
  return Math.hypot(path.x[to] - path.x[from], path.y[to] - path.y[from], path.z[to] - path.z[from]) / (path.t[to] - path.t[from]);
}
