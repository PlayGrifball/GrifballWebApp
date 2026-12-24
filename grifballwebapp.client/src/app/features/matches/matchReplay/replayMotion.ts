/**
 * How a player moves, smoothed for the eye. The film has a place 20 times a second, in steps of 4 cm: taken as they are,
 * a runner's speed jumps by most of a meter a second from one place to the next, one who stands trembles, and the clips
 * chosen by speed and direction change places with them. A life is known from its first tick to its last, so it is
 * smoothed looking as far ahead as back: nothing lags, and nothing depends on what was shown before (a replay can be
 * scrubbed and played backward).
 */
import { movingShare, sprintShare, thrownShare } from './replayAnimation';
import { ReplayLife } from './replayFile';

/** A time off the floor: from the tick the feet leave it to the tick they are back, and how high it goes (meters). */
export interface Flight { from: number, to: number, peak: number }

/** A life's motion on an even grid of ticks. */
export interface MotionTrack {
  /** The tick of the grid's first point, and the ticks between two. */
  from: number,
  step: number,
  /** Where they are on the ground (the film's feet), never more than `strayFeet` from where the film has them. */
  x: Float64Array,
  y: Float64Array,
  /** The way the lower body faces: the aim, slower to turn (radians, unwound: a full turn is 2 pi on). */
  body: Float64Array,
  /** How fast they go ahead and to the left of the way the lower body faces, in meters a second. */
  ahead: Float64Array,
  left: Float64Array,
  /** How much of a sprint they are in and how much they are thrown (replayAnimation.ts), each coming and going over a tenth of a second or two. */
  sprint: Float64Array,
  thrown: Float64Array,
  /** How much they move rather than stand, the same way. */
  moving: Float64Array,
  flights: Flight[],
}

/** The motion at a moment: MotionTrack's columns there. */
export interface MotionMoment {
  x: number, y: number, body: number,
  /** Meters a second, and which way against the lower body, in degrees to its left (as Motion's). */
  speed: number, direction: number, sprint: number, thrown: number, moving: number,
  /** The flight they are in or next to: how much of the pose it has, how far through it they are (0 to 1); null on the floor. */
  air: { weight: number, through: number } | null,
  /** Their last landing: seconds since, and how high they had been; null when not lately. */
  landed: { since: number, peak: number } | null,
}

/** Ticks between two points of the grid: the film's own. */
const gridStep = 3;
/** How wide the smoothing is, in points of the grid (a Gaussian's deviation): of the place, of the speed over it, of the lower body's turning. */
const placeWidth = 1.2;
const speedWidth = 1.3;
const bodyWidth = 2.4;
/** And of the gait's changes, from a run to a sprint and into a throw. */
const gaitWidth = 1.6;
/** The furthest smoothing may move a player from where the film has them, in feet: about the film's own step, so a blow's kick stays where it is. */
export const strayFeet = 0.17;
/** Off the floor by more than this (meters) they are in the air, when it goes higher than the second at its highest: less is a step. */
const offFloor = 0.12;
const flightFrom = 0.4;
/** How long the pose of the air takes to come in as they leave the floor and to go as they land, in ticks. */
const airIn = 6;
const airOut = 5;
/** The most ticks between the last sample on the floor and the first off it, or the other way about. */
const leavesWithin = 6;
/** How long a landing is told of, in seconds. */
const landedWithin = 0.6;

/** A column smoothed by a Gaussian of a width in points, looking both ways; at the ends by what there is. */
export function smoothed(column: ArrayLike<number>, width: number): Float64Array {
  const reach = Math.ceil(width * 2.5);
  const weights = Array.from({ length: reach + 1 }, (_, i) => Math.exp(-(i * i) / (2 * width * width)));
  const out = new Float64Array(column.length);
  for (let i = 0; i < out.length; i++) {
    let sum = 0;
    let all = 0;
    // As far back as ahead: a one-sided end would pull a runner's first and last places inward
    const near = Math.min(reach, i, out.length - 1 - i);
    for (let k = -near; k <= near; k++) {
      sum += column[i + k] * weights[Math.abs(k)];
      all += weights[Math.abs(k)];
    }
    out[i] = sum / all;
  }
  return out;
}

/** A life's column on the grid: straight between its samples. */
function onGrid(t: Float64Array, column: Float64Array, points: number): Float64Array {
  const out = new Float64Array(points);
  let at = 0;
  for (let i = 0; i < points; i++) {
    const tick = Math.min(t[0] + i * gridStep, t[t.length - 1]);
    while (at < t.length - 2 && t[at + 1] <= tick) at++;
    const span = t[at + 1] - t[at];
    out[i] = column[at] + (span > 0 ? (column[at + 1] - column[at]) * Math.min(1, (tick - t[at]) / span) : 0);
  }
  return out;
}

/** An angle's shorter way round, -pi to pi. */
export function shorter(angle: number): number {
  const turned = angle % (2 * Math.PI);
  if (turned > Math.PI) return turned - 2 * Math.PI;
  return turned < -Math.PI ? turned + 2 * Math.PI : turned;
}

/** Angles made to run on past a full turn, so that they can be averaged. */
function unwound(angles: Float64Array): Float64Array {
  const out = Float64Array.from(angles);
  for (let i = 1; i < out.length; i++) out[i] = out[i - 1] + shorter(angles[i] - angles[i - 1]);
  return out;
}

/** A column's change a point, in the middle of each. */
function slopes(column: Float64Array): Float64Array {
  return column.map((_, i) => {
    const [before, after] = [Math.max(0, i - 1), Math.min(column.length - 1, i + 1)];
    return after > before ? (column[after] - column[before]) / (after - before) : 0;
  });
}

/** The times a life is off the floor. */
export function flightsOf(life: ReplayLife, metersPerFoot: number): Flight[] {
  const flights: Flight[] = [];
  const height = (i: number) => life.above[i] * metersPerFoot;
  let i = 0;
  while (i < life.t.length) {
    if (height(i) <= offFloor) {
      i++;
      continue;
    }
    const first = i;
    let peak = 0;
    while (i < life.t.length && height(i) > offFloor) peak = Math.max(peak, height(i++));
    if (peak < flightFrom) continue;
    // From the last sample on the floor to the first back on it; a life that begins or ends in the air was so before, or would be after
    // (who stands still has no samples for seconds: they leave the floor just before the first one off it)
    flights.push({
      from: first > 0 ? Math.max(life.t[first - 1], life.t[first] - leavesWithin) : life.t[0] - 30,
      to: i < life.t.length ? Math.min(life.t[i], life.t[i - 1] + leavesWithin) : life.t[life.t.length - 1] + 30, peak,
    });
  }
  return flights;
}

/** A life's motion, smoothed. `metersPerFoot` turns the film's feet into the clips' meters. */
export function motionTrack(life: ReplayLife, tickRate: number, metersPerFoot: number): MotionTrack {
  const points = Math.max(2, Math.ceil((life.t[life.t.length - 1] - life.t[0]) / gridStep) + 1);
  const [rawX, rawY] = [onGrid(life.t, life.x, points), onGrid(life.t, life.y, points)];
  const near = (raw: Float64Array) => smoothed(raw, placeWidth).map((value, i) => Math.max(raw[i] - strayFeet, Math.min(raw[i] + strayFeet, value)));
  const [x, y] = [near(rawX), near(rawY)];
  const perSecond = (tickRate / gridStep) * metersPerFoot;
  const [eastward, northward] = [smoothed(slopes(x), speedWidth), smoothed(slopes(y), speedWidth)];
  // A life the film has no aim for faces the way it goes: it only ever runs ahead
  const facing = life.yaw ? onGrid(life.t, unwound(life.yaw), points) : unwound(eastward.map((east, i) => Math.atan2(northward[i], east)));
  const body = smoothed(facing, bodyWidth);
  const ahead = body.map((yaw, i) => (eastward[i] * Math.cos(yaw) + northward[i] * Math.sin(yaw)) * perSecond);
  const left = body.map((yaw, i) => (northward[i] * Math.cos(yaw) - eastward[i] * Math.sin(yaw)) * perSecond);
  return {
    from: life.t[0], step: gridStep, x, y, body, ahead, left,
    sprint: smoothed(ahead.map((a, i) => sprintShare(Math.hypot(a, left[i]), (Math.atan2(left[i], a) * 180) / Math.PI)), gaitWidth),
    thrown: smoothed(ahead.map((a, i) => thrownShare(Math.hypot(a, left[i]))), gaitWidth),
    moving: smoothed(ahead.map((a, i) => movingShare(Math.hypot(a, left[i]))), gaitWidth),
    flights: flightsOf(life, metersPerFoot),
  };
}

/** 0 at or below `from`, 1 at or above `to`, eased at both ends. */
export function eased(value: number, from: number, to: number): number {
  const part = Math.max(0, Math.min(1, (value - from) / (to - from)));
  return part * part * (3 - 2 * part);
}

/** A column of a track at a tick, straight between two points. */
export function along(track: MotionTrack, column: ArrayLike<number>, tick: number): number {
  const at = Math.max(0, Math.min(column.length - 1, (tick - track.from) / track.step));
  const i = Math.min(Math.floor(at), column.length - 2);
  return column[i] + (column[i + 1] - column[i]) * (at - i);
}

/** How a life moves at a tick. */
export function motionAt(track: MotionTrack, tick: number, tickRate: number): MotionMoment {
  const [ahead, left] = [along(track, track.ahead, tick), along(track, track.left, tick)];
  let air: MotionMoment['air'] = null;
  let landed: MotionMoment['landed'] = null;
  for (const { from, to, peak } of track.flights) {
    if (tick < from) break;
    if (tick >= to && (tick - to) / tickRate < landedWithin) landed = { since: (tick - to) / tickRate, peak };
    if (tick >= to + airOut) continue;
    const weight = eased(tick, from, from + airIn) * (1 - eased(tick, to - 1, to + airOut));
    if (weight > 0) air = { weight, through: Math.max(0, Math.min(1, (tick - from) / (to - from))) };
  }
  return {
    x: along(track, track.x, tick), y: along(track, track.y, tick), body: along(track, track.body, tick),
    speed: Math.hypot(ahead, left), direction: (Math.atan2(left, ahead) * 180) / Math.PI,
    sprint: along(track, track.sprint, tick), thrown: along(track, track.thrown, tick), moving: along(track, track.moving, tick), air, landed,
  };
}
