/**
 * A body that falls: points at a Spartan's joints, tied by its bones, thrown and pulled down, stopped by the floor and
 * the court's walls. Plain numbers in and out, stepped at a fixed rate from the moment of death and every step kept,
 * so the body is the same at a moment however the replay gets there: played, scrubbed backward, or jumped into.
 */

/** The joints that are points of the body, in the points' order (the Spartan's own bone names). */
export const fallJoints = [
  'b_pelvis', 'b_neck0', 'b_head',
  'b_l_upperarm', 'b_r_upperarm', 'b_l_forearm', 'b_r_forearm', 'b_l_hand', 'b_r_hand',
  'b_l_thigh', 'b_r_thigh', 'b_l_calf', 'b_r_calf', 'b_l_foot', 'b_r_foot', 'b_l_toe', 'b_r_toe',
] as const;

const [pelvis, neck, head, leftShoulder, rightShoulder, leftElbow, rightElbow, leftHand, rightHand,
  leftHip, rightHip, leftKnee, rightKnee, leftAnkle, rightAnkle, leftToe, rightToe] = fallJoints.map((_, i) => i);

/** How thick the armor is about each joint (meters): how near the floor and the walls its point comes. */
const thick = [0.17, 0.14, 0.15, 0.15, 0.15, 0.09, 0.09, 0.07, 0.07, 0.15, 0.15, 0.1, 0.1, 0.09, 0.09, 0.05, 0.05];
/** How easily each joint is moved by what ties it to the others: the chest and hips least. */
const light = [0.6, 0.7, 1.2, 0.8, 0.8, 1.6, 1.6, 2.2, 2.2, 0.7, 0.7, 1.3, 1.3, 1.7, 1.7, 2.6, 2.6];

/** A thing dropped (a hammer, a sword): its two ends and a third point to its side, so that it has a roll; how thick each is. */
export interface Dropped { points: readonly number[], thick: readonly [number, number, number] }

/** Where and how a fall begins, in meters: x and z the ground, y up. */
export interface FallStart {
  /** Each joint's place, and its speed (meters a second), three numbers a joint. */
  at: ArrayLike<number>,
  going: ArrayLike<number>,
  dropped: Dropped | null,
  /** The floor's height, and the box the walls stand on: least x, least z, most x, most z. */
  floor: number,
  walls: readonly [number, number, number, number],
}

/** Steps a second, and how often each step settles the ties. */
export const fallRate = 120;
const settles = 6;
/** What falls speeds up by this (meters a second, a second): MEASURED on players in the air (a film, 2,270 samples: 15.7, half of them 14.6 to 16.4). INFERRED that bodies fall as they do. */
const gravity = 15.7;
/** Hips lower than this over the floor (meters) are on their way to rest. */
const low = 0.8;
/** What of a push into the floor or a wall holds against sliding along it. */
const grip = 0.7;
/** What is left of the joints' speed against the whole body's after each step: a suit of armor does not flail on. */
const limp = 0.985;
/** On the floor for longer than the first (seconds), a body comes to rest, all the sooner the longer: by so much of its speed a step from the second on. */
const tiresFrom = 0.8;
const tiredBy = 2.2;
const tired = 0.05;
/** Slower than this (meters a second, its fastest joint) for so many steps, the body lies still from then on. */
const stillBelow = 0.12;
const stillSteps = 18;
/** A fall is not followed longer than this, in seconds. */
export const fallSeconds = 6;

/** Two points tied: at `length` when stiff; else no nearer than `least` and no further than `most`. */
interface Tie { a: number, b: number, least: number, most: number }

const pairs = (at: ArrayLike<number>, a: number, b: number) =>
  Math.hypot(at[a * 3] - at[b * 3], at[a * 3 + 1] - at[b * 3 + 1], at[a * 3 + 2] - at[b * 3 + 2]);

/** The ties of a body: its bones at their length, and how near and how far its other joints come of each other. */
function tiesOf(at: ArrayLike<number>): Tie[] {
  const bone = (a: number, b: number): Tie => ({ a, b, least: pairs(at, a, b), most: pairs(at, a, b) });
  // A pose they died in that is past a limit is allowed: put right at once, it would throw the body about
  const limit = (a: number, b: number, least: number, most: number): Tie => ({ a, b, least: Math.min(least, pairs(at, a, b)), most: Math.max(most, pairs(at, a, b)) });
  const reach = (a: number, b: number, c: number) => pairs(at, a, b) + pairs(at, b, c);
  const torso = pairs(at, pelvis, neck);
  const ties = [
    bone(pelvis, neck), bone(neck, head), bone(leftShoulder, rightShoulder), bone(neck, leftShoulder), bone(neck, rightShoulder),
    bone(leftHip, rightHip), bone(pelvis, leftHip), bone(pelvis, rightHip),
    // The head nods but does not fold into the chest
    limit(head, pelvis, torso * 1.12, torso + pairs(at, neck, head)),
    limit(head, leftShoulder, 0.24, 0.5), limit(head, rightShoulder, 0.24, 0.5),
  ];
  // The trunk bends and twists a little between the hips and the shoulders
  for (const shoulder of [leftShoulder, rightShoulder]) {
    ties.push(limit(shoulder, pelvis, torso * 0.92, torso * 1.12));
    for (const hip of [leftHip, rightHip]) ties.push(limit(shoulder, hip, torso * 0.82, torso * 1.2));
  }
  for (const [shoulder, elbow, hand, hip, knee, ankle, toe] of [
    [leftShoulder, leftElbow, leftHand, leftHip, leftKnee, leftAnkle, leftToe],
    [rightShoulder, rightElbow, rightHand, rightHip, rightKnee, rightAnkle, rightToe],
  ]) {
    const [arm, leg] = [reach(shoulder, elbow, hand), reach(hip, knee, ankle)];
    ties.push(
      bone(shoulder, elbow), bone(elbow, hand), bone(hip, knee), bone(knee, ankle), bone(ankle, toe),
      limit(shoulder, hand, arm * 0.42, arm * 0.985), limit(hip, ankle, leg * 0.5, leg * 0.985),
      limit(knee, toe, pairs(at, knee, ankle) * 0.98, pairs(at, knee, ankle) + pairs(at, ankle, toe) * 0.6),
      // Neither limb goes into the body
      limit(elbow, pelvis, 0.3, 9), limit(hand, pelvis, 0.27, 9), limit(hand, neck, 0.26, 9), limit(elbow, neck, 0.2, 9),
      limit(knee, neck, torso * 0.85, 9));
  }
  ties.push(limit(leftKnee, rightKnee, 0.24, 0.95), limit(leftAnkle, rightAnkle, 0.2, 1.3), limit(leftKnee, rightHip, 0.3, 9), limit(rightKnee, leftHip, 0.3, 9), limit(leftHand, rightHand, 0.16, 9));
  return ties;
}

/** A knee bends one way only: how far (meters) its middle may stand to the wrong side of the line from hip to ankle. */
const kneeSlack = 0.01;

/** One body falling. */
export interface Fall {
  /** The points at a time after the death, in seconds: the joints' three numbers each in `fallJoints` order, then the dropped thing's three points. */
  at(seconds: number): Float32Array,
  /** The steps worked out so far (for the cost: a body that lies still takes none). */
  readonly steps: number,
}

/** Starts a fall. */
export function fallFrom(start: FallStart): Fall {
  const joints = fallJoints.length;
  const count = joints + (start.dropped ? 3 : 0);
  const now = new Float64Array(count * 3);
  const last = new Float64Array(count * 3);
  const radius = [...thick, ...(start.dropped?.thick ?? [])];
  const weight = [...light, ...(start.dropped ? [1, 0.4, 1] : [])];
  const every = 1 / fallRate;
  for (let i = 0; i < joints * 3; i++) {
    now[i] = start.at[i];
    last[i] = start.at[i] - start.going[i] * every;
  }
  const ties = tiesOf(start.at);
  if (start.dropped) {
    // The thing leaves the hand as the hand goes
    for (let i = 0; i < 9; i++) {
      now[joints * 3 + i] = start.dropped.points[i];
      last[joints * 3 + i] = start.dropped.points[i] - start.going[rightHand * 3 + (i % 3)] * every * (i < 3 ? 1 : 0.8);
    }
    for (const [a, b] of [[0, 1], [1, 2], [0, 2]]) {
      const length = pairs(now, joints + a, joints + b);
      ties.push({ a: joints + a, b: joints + b, least: length, most: length });
    }
  }
  const kept: Float32Array[] = [Float32Array.from(now)];
  let quiet = 0;
  /** Steps in which the hips were low. */
  let lain = 0;
  let still = false;

  const settle = ({ a, b, least, most }: Tie) => {
    const [i, j] = [a * 3, b * 3];
    const [x, y, z] = [now[j] - now[i], now[j + 1] - now[i + 1], now[j + 2] - now[i + 2]];
    const length = Math.sqrt(x * x + y * y + z * z) || 1e-6;
    const wanted = Math.max(least, Math.min(most, length));
    if (wanted === length) return;
    const share = (length - wanted) / length / (weight[a] + weight[b]);
    const [mine, theirs] = [share * weight[a], share * weight[b]];
    now[i] += x * mine; now[i + 1] += y * mine; now[i + 2] += z * mine;
    now[j] -= x * theirs; now[j + 1] -= y * theirs; now[j + 2] -= z * theirs;
  };

  /** Keeps a knee on the front of its leg: ahead of the line from hip to ankle, as the hips stand. */
  const knee = (hip: number, middle: number, ankle: number) => {
    const [h, k, f] = [hip * 3, middle * 3, ankle * 3];
    const [lx, ly, lz] = [now[f] - now[h], now[f + 1] - now[h + 1], now[f + 2] - now[h + 2]];
    // The hips' right, across which the leg swings; ahead is square to it and to the leg
    const [l, r] = [leftHip * 3, rightHip * 3];
    const [rx, ry, rz] = [now[r] - now[l], now[r + 1] - now[l + 1], now[r + 2] - now[l + 2]];
    const [ax, ay, az] = [ry * lz - rz * ly, rz * lx - rx * lz, rx * ly - ry * lx];
    const long = Math.sqrt(ax * ax + ay * ay + az * az);
    if (long < 1e-4) return;
    const out = ((now[k] - now[h] - lx / 2) * ax + (now[k + 1] - now[h + 1] - ly / 2) * ay + (now[k + 2] - now[h + 2] - lz / 2) * az) / long;
    if (out >= -kneeSlack) return;
    const push = (-kneeSlack - out) / long / 2;
    now[k] += ax * push; now[k + 1] += ay * push; now[k + 2] += az * push;
    for (const end of [h, f]) {
      now[end] -= (ax * push) / 2; now[end + 1] -= (ay * push) / 2; now[end + 2] -= (az * push) / 2;
    }
  };

  /** Keeps a point off a floor or wall it has gone into, by as much, and held against sliding by that push. */
  const stop = (i: number, axis: 0 | 1 | 2, into: number, toward: 1 | -1) => {
    if (into <= 0) return;
    const at = i * 3;
    now[at + axis] += into * toward;
    const [u, v] = [at + ((axis + 1) % 3), at + ((axis + 2) % 3)];
    const [slideU, slideV] = [now[u] - last[u], now[v] - last[v]];
    const slide = Math.sqrt(slideU * slideU + slideV * slideV);
    if (slide < 1e-9) return;
    const held = Math.min(1, (into * grip) / slide);
    now[u] -= slideU * held;
    now[v] -= slideV * held;
  };

  /** Moves every point on by its own speed and the pull down. */
  const drift = () => {
    // The body's own speed, which its joints' come nearer to
    let [mx, my, mz] = [0, 0, 0];
    for (let i = 0; i < joints; i++) {
      mx += now[i * 3] - last[i * 3]; my += now[i * 3 + 1] - last[i * 3 + 1]; mz += now[i * 3 + 2] - last[i * 3 + 2];
    }
    mx /= joints; my /= joints; mz /= joints;
    const left = 1 - tired * Math.max(0, Math.min(1, (lain * every - tiresFrom) / (tiredBy - tiresFrom)));
    for (let i = 0; i < count; i++) {
      const at = i * 3;
      const [vx, vy, vz] = [now[at] - last[at], now[at + 1] - last[at + 1], now[at + 2] - last[at + 2]];
      last[at] = now[at]; last[at + 1] = now[at + 1]; last[at + 2] = now[at + 2];
      const own = i < joints;
      now[at] += left * (own ? mx + (vx - mx) * limp : vx);
      now[at + 1] += left * (own ? my + (vy - my) * limp : vy) - gravity * every * every;
      now[at + 2] += left * (own ? mz + (vz - mz) * limp : vz);
    }
  };

  const step = () => {
    drift();
    for (let round = 0; round < settles; round++) {
      for (const tie of ties) settle(tie);
      knee(leftHip, leftKnee, leftAnkle);
      knee(rightHip, rightKnee, rightAnkle);
      for (let i = 0; i < count; i++) {
        const [x, y, z] = [now[i * 3], now[i * 3 + 1], now[i * 3 + 2]];
        stop(i, 1, start.floor + radius[i] - y, 1);
        stop(i, 0, start.walls[0] + radius[i] - x, 1);
        stop(i, 0, x - start.walls[2] + radius[i], -1);
        stop(i, 2, start.walls[1] + radius[i] - z, 1);
        stop(i, 2, z - start.walls[3] + radius[i], -1);
      }
    }
    if (now[1] < start.floor + low) lain++;
    let fastest = 0;
    for (let i = 0; i < count; i++)
      fastest = Math.max(fastest, Math.hypot(now[i * 3] - last[i * 3], now[i * 3 + 1] - last[i * 3 + 1], now[i * 3 + 2] - last[i * 3 + 2]) * fallRate);
    quiet = fastest < stillBelow ? quiet + 1 : 0;
    still = quiet >= stillSteps || kept.length >= fallSeconds * fallRate;
    kept.push(Float32Array.from(now));
  };

  const between = new Float32Array(count * 3);
  return {
    at(seconds) {
      const wanted = Math.max(0, seconds) * fallRate;
      while (!still && kept.length <= Math.ceil(wanted)) step();
      const end = kept.length - 1;
      if (wanted >= end) return kept[end];
      const from = Math.floor(wanted);
      const [a, b, part] = [kept[from], kept[from + 1], wanted - from];
      for (let i = 0; i < between.length; i++) between[i] = a[i] + (b[i] - a[i]) * part;
      return between;
    },
    get steps() { return kept.length - 1; },
  };
}
