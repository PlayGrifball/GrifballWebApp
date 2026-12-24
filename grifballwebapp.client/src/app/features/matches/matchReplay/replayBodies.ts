/**
 * A Spartan's ragdoll as the game builds it: solid parts with their own weight and shape, hung from each other by joints
 * that turn only so far. Which parts, how heavy and how far comes with the clips every Spartan shares (the render
 * service's `shared` file, its scene's `ragdoll`), read from the game. How they are moved is ours: positions first, then
 * the speeds those moves amount to, in small steps of a fixed length from the moment the body lets go, each kept, so the
 * body is the same at a moment however the replay gets there.
 */

type Three3 = readonly [number, number, number];

/** One solid part, in its bone's own axes: meters and kilograms. */
export interface RagdollBody {
  bone: string,
  mass: number,
  center: Three3,
  inertia: Three3,
  /** What of its speed, and of its turning, the air takes in a second. */
  drag: readonly [number, number],
  /** The balls its shape is spanned by: x, y, z and how thick. Two are a capsule's ends; more, a block's corners. */
  balls: readonly (readonly [number, number, number, number])[],
}

/** What ties a part to the one it hangs from: where, and the axes its turning is told by, in the part's and in the other's bone. */
interface Tied { bone: string, to: string, at: Three3, along: readonly [Three3, Three3], side: readonly [Three3, Three3] }

/** The whole ragdoll. Degrees. */
export interface Ragdoll {
  bodies: readonly RagdollBody[],
  joints: readonly (Tied & { twist: number, cone: number, plane: readonly [number, number] })[],
  hinges: readonly (Tied & { bend: readonly [number, number] })[],
  /** The parts that stop each other, by their places in `bodies`. */
  pairs: readonly (readonly [number, number])[],
}

/** Where the parts are and how fast they go as the body lets go: seven numbers a part (its bone's place and turn: x, y, z, w last) and six (its middle's speed, its turning in radians a second). */
export interface BodiesStart {
  places: ArrayLike<number>,
  going: ArrayLike<number>,
  floor: number,
  /** The box the walls stand on: least x, least z, most x, most z. */
  walls: readonly [number, number, number, number],
}

/** A fall worked out as far as it was asked for. */
export interface BodiesFall {
  /** Seven numbers a part at a time since the start, in seconds: its bone's place and turn. */
  at(seconds: number): Float32Array,
  /** The kept steps so far: a body that lies still takes no more. */
  readonly steps: number,
}

/** Steps kept in a second, and into how many each is worked out. */
export const keptRate = 60;
const parts = 6;
const every = 1 / (keptRate * parts);
/** MEASURED on the film's players in the air; the game lets its dead fall as they do. */
const gravity = 15.7;
/** The game's own numbers for a Spartan's armor on anything: how it grips, and how it bounces. */
const grip = 0.5;
const bounce = 0.4;
/** Slower than this into the floor (meters a second), nothing bounces. */
const bouncesFrom = 1.5;
/** What of the turning of two tied parts against each other their joint takes in a second. OURS: the game's friction is in units not known. */
const stiff = 5;
const holds = 1 - Math.exp(-stiff * every);
/** What of a body was in the floor or a wall as it was let go comes out over this many seconds: put right at once, it would throw the body about. */
const eases = 0.5;
/** Lying longer than the first (seconds), a body loses its last speed, all of it from the second on. OURS: the game puts one to sleep. */
const tiresFrom = 0.5;
const tiredBy = 1.6;
const low = 0.65;
/** Slower than this (meters a second, and radians) for so many kept steps, it lies still for good. */
const stillBelow = 0.1;
const stillSteps = 10;
/** A fall is not followed longer than this, in seconds. */
const longest = 6;
const radians = Math.PI / 180;
const tiny = 1e-9;

/** How far past its limits a joint still is, since the pose it was let go in: it may come back within them by itself, but go no further out, and nothing pushes it. Twist, cone, and the least and most of its plane or its bend. */
interface Past { twist: number, cone: number, least: number, most: number }
interface Joint {
  a: number, b: number,
  at: Three3, from: Three3,
  along: readonly [Three3, Three3], side: readonly [Three3, Three3],
  hinge: boolean, twist: number, cone: number, least: number, most: number, past: Past,
}

const cross = (a: ArrayLike<number>, b: ArrayLike<number>, into: Float64Array) => {
  const x = a[1] * b[2] - a[2] * b[1], y = a[2] * b[0] - a[0] * b[2], z = a[0] * b[1] - a[1] * b[0];
  into[0] = x; into[1] = y; into[2] = z;
  return into;
};
const dot = (a: ArrayLike<number>, b: ArrayLike<number>) => a[0] * b[0] + a[1] * b[1] + a[2] * b[2];
const unit = (v: Float64Array) => {
  const long = Math.sqrt(dot(v, v));
  if (long > tiny) { v[0] /= long; v[1] /= long; v[2] /= long; }
  return long;
};

/** Starts a fall. */
export function bodiesFrom(ragdoll: Ragdoll, start: BodiesStart): BodiesFall {
  const { bodies } = ragdoll;
  const count = bodies.length;
  // Where each part's middle is and how it is turned, now and a step before; how fast it goes and turns
  const p = new Float64Array(count * 3);
  const q = new Float64Array(count * 4);
  const pWas = new Float64Array(count * 3);
  const qWas = new Float64Array(count * 4);
  const v = new Float64Array(count * 3);
  const w = new Float64Array(count * 3);
  /** Each part's own three numbers of `w`. */
  const turning = Array.from({ length: count }, (_, i) => w.subarray(i * 3, i * 3 + 3));
  /** Each part's axes in the scene: its turn as nine numbers, refreshed whenever it turns. */
  const m = new Float64Array(count * 9);
  const light = Float64Array.from(bodies, body => 1 / body.mass);
  const lightTurn = Float64Array.from(bodies.flatMap(body => body.inertia.map(i => 1 / i)));

  const axes = (i: number) => {
    const j = i * 4;
    const x = q[j], y = q[j + 1], z = q[j + 2], r = q[j + 3];
    const o = i * 9;
    m[o] = 1 - 2 * (y * y + z * z); m[o + 1] = 2 * (x * y - z * r); m[o + 2] = 2 * (x * z + y * r);
    m[o + 3] = 2 * (x * y + z * r); m[o + 4] = 1 - 2 * (x * x + z * z); m[o + 5] = 2 * (y * z - x * r);
    m[o + 6] = 2 * (x * z - y * r); m[o + 7] = 2 * (y * z + x * r); m[o + 8] = 1 - 2 * (x * x + y * y);
  };
  /** A direction in a part's own axes, in the scene's. */
  const out = (i: number, d: ArrayLike<number>, into: Float64Array) => {
    const o = i * 9;
    const x = d[0], y = d[1], z = d[2];
    into[0] = m[o] * x + m[o + 1] * y + m[o + 2] * z;
    into[1] = m[o + 3] * x + m[o + 4] * y + m[o + 5] * z;
    into[2] = m[o + 6] * x + m[o + 7] * y + m[o + 8] * z;
    return into;
  };
  const inward = new Float64Array(3);
  /** What a push to turn does to a part: its turning, in the scene's axes. */
  const eased = (i: number, d: ArrayLike<number>, into: Float64Array) => {
    const o = i * 9;
    for (let k = 0; k < 3; k++) inward[k] = (m[o + k] * d[0] + m[o + 3 + k] * d[1] + m[o + 6 + k] * d[2]) * lightTurn[i * 3 + k];
    return out(i, inward, into);
  };
  /** Turns a part a little: by `share` radians about `d`, whatever its length. */
  const turn = (i: number, d: ArrayLike<number>, share: number) => {
    const o = i * 4;
    const x = q[o], y = q[o + 1], z = q[o + 2], r = q[o + 3];
    const a = d[0] * share / 2, b = d[1] * share / 2, c = d[2] * share / 2;
    const nx = x + a * r + b * z - c * y, ny = y + b * r + c * x - a * z, nz = z + c * r + a * y - b * x, nr = r - a * x - b * y - c * z;
    const long = Math.sqrt(nx * nx + ny * ny + nz * nz + nr * nr);
    q[o] = nx / long; q[o + 1] = ny / long; q[o + 2] = nz / long; q[o + 3] = nr / long;
    axes(i);
  };

  const place = (i: number, body: RagdollBody, places: ArrayLike<number>, from: number, going: ArrayLike<number>, speeds: number) => {
    for (let k = 0; k < 4; k++) q[i * 4 + k] = places[from + 3 + k];
    axes(i);
    out(i, body.center, t1);
    for (let k = 0; k < 3; k++) {
      p[i * 3 + k] = places[from + k] + t1[k];
      v[i * 3 + k] = going[speeds + k];
      w[i * 3 + k] = going[speeds + 3 + k];
    }
  };
  const [t1, t2, t3, t4, t5, t6] = Array.from({ length: 6 }, () => new Float64Array(3));
  const [aAlong, bAlong, aSide, bSide] = Array.from({ length: 4 }, () => new Float64Array(3));
  bodies.forEach((body, i) => place(i, body, start.places, i * 7, start.going, i * 6));

  const indexOf = new Map(bodies.map((body, i) => [body.bone, i]));
  const minus = (one: Three3, other: Three3): Three3 => [one[0] - other[0], one[1] - other[1], one[2] - other[2]];
  /** The bone's own origin, in the axes of the part it hangs from: where the two are tied as the body lets go, which for a shoulder is where the pose held it. */
  const hung = (a: number, b: number): Three3 => {
    out(a, bodies[a].center, t1);
    for (let k = 0; k < 3; k++) t2[k] = p[a * 3 + k] - t1[k] - p[b * 3 + k];
    const o = b * 9;
    return [0, 1, 2].map(k => m[o + k] * t2[0] + m[o + 3 + k] * t2[1] + m[o + 6 + k] * t2[2]) as unknown as Three3;
  };
  const nothing = (): Past => ({ twist: 0, cone: 0, least: 0, most: 0 });
  const jointOf = (tie: Tied, limits: Pick<Joint, 'hinge' | 'twist' | 'cone' | 'least' | 'most'>): Joint => {
    const [a, b] = [indexOf.get(tie.bone)!, indexOf.get(tie.to)!];
    return { a, b, at: hung(a, b), from: minus([0, 0, 0], bodies[a].center), along: tie.along, side: tie.side, ...limits, past: nothing() };
  };
  const joints = [
    ...ragdoll.joints.map(joint => jointOf(joint, { hinge: false, twist: joint.twist * radians, cone: joint.cone * radians, least: joint.plane[0] * radians, most: joint.plane[1] * radians })),
    ...ragdoll.hinges.map(joint => jointOf(joint, { hinge: true, twist: 0, cone: 0, least: joint.bend[0] * radians, most: joint.bend[1] * radians })),
  ];

  const facing = ({ a, b, along, side }: Joint) => {
    out(a, along[0], aAlong); out(b, along[1], bAlong);
    out(a, side[0], aSide); out(b, side[1], bSide);
  };
  /** How far a hinge is bent, the way the game counts. */
  const bentOf = () => {
    cross(bAlong, bSide, t1);
    return -Math.atan2(dot(cross(aAlong, bAlong, t2), t1), dot(aAlong, bAlong));
  };
  /** How far a joint is twisted about the way it points; that way is left in `t3`. */
  const twistOf = () => {
    for (let k = 0; k < 3; k++) t3[k] = aAlong[k] + bAlong[k];
    if (unit(t3) < 1e-3) return 0;
    const [ours, theirs] = [dot(aSide, t3), dot(bSide, t3)];
    for (let k = 0; k < 3; k++) { t1[k] = aSide[k] - t3[k] * ours; t2[k] = bSide[k] - t3[k] * theirs; }
    return Math.atan2(dot(cross(t2, t1, t4), t3), dot(t1, t2));
  };
  const asin = (x: number) => Math.asin(Math.max(-1, Math.min(1, x)));
  const over = (value: number, joint: Joint) => ({ least: Math.max(0, joint.least - value), most: Math.max(0, value - joint.most) });
  for (const joint of joints) {
    facing(joint);
    joint.past = joint.hinge
      ? { ...nothing(), ...over(bentOf(), joint) }
      : { twist: Math.max(0, Math.abs(twistOf()) - joint.twist), cone: Math.max(0, Math.acos(Math.max(-1, Math.min(1, dot(aAlong, bAlong)))) - joint.cone), ...over(asin(dot(aAlong, bSide)), joint) };
  }

  /** Turns two parts against each other about a unit axis until the first has turned by `by` more than the other. */
  const swing = (a: number, b: number, axis: Float64Array, by: number) => {
    eased(a, axis, t5); eased(b, axis, t6);
    const share = by / (dot(axis, t5) + dot(axis, t6));
    turn(a, t5, share); turn(b, t6, -share);
  };
  /** How far outside of its limits a value is. */
  const outside = (value: number, least: number, most: number) => {
    if (value > most) return value - most;
    return value < least ? value - least : 0;
  };

  /** What a joint has come back by itself it does not go out again. */
  const settled = (past: Past, value: number, joint: Joint) => {
    past.least = Math.max(0, Math.min(past.least, joint.least - value));
    past.most = Math.max(0, Math.min(past.most, value - joint.most));
  };
  const bend = (joint: Joint) => {
    const { a, b, past } = joint;
    facing(joint);
    // The two axes the hinge turns about, one upon the other
    cross(aAlong, aSide, t1); cross(bAlong, bSide, t2);
    cross(t1, t2, t3);
    const off = unit(t3);
    if (off > 1e-6) { swing(a, b, t3, asin(off)); facing(joint); }
    const bent = bentOf();
    const wrong = outside(bent, joint.least - past.least, joint.most + past.most);
    settled(past, bent, joint);
    if (wrong !== 0) { cross(bAlong, bSide, t3); swing(a, b, t3, -wrong); }
  };
  const swivel = (joint: Joint) => {
    const { a, b, past } = joint;
    facing(joint);
    const wide = Math.acos(Math.max(-1, Math.min(1, dot(aAlong, bAlong)))) - joint.cone;
    const cone = wide - past.cone;
    past.cone = Math.max(0, Math.min(past.cone, wide));
    if (cone > 0 && unit(cross(aAlong, bAlong, t3)) > 1e-6) { swing(a, b, t3, cone); facing(joint); }
    const leans = asin(dot(aAlong, bSide));
    const plane = outside(leans, joint.least - past.least, joint.most + past.most);
    settled(past, leans, joint);
    if (plane !== 0 && unit(cross(aAlong, bSide, t3)) > 1e-6) { swing(a, b, t3, -plane); facing(joint); }
    const turnedBy = twistOf();
    const most = joint.twist + past.twist;
    const twist = outside(turnedBy, -most, most);
    past.twist = Math.max(0, Math.min(past.twist, Math.abs(turnedBy) - joint.twist));
    if (twist !== 0) swing(a, b, t3, -twist);
  };

  const [ra, rb, n, na, nb, move] = Array.from({ length: 6 }, () => new Float64Array(3));
  /** How easily a part gives where it is pushed: at an arm from its middle, along a unit way. The turning it takes is left in `into`. */
  const gives = (i: number, arm: Float64Array, way: Float64Array, into: Float64Array) => {
    eased(i, cross(arm, way, t1), into);
    return light[i] + dot(t1, into);
  };
  const shift = (i: number, way: Float64Array, by: number) => {
    p[i * 3] += way[0] * by * light[i]; p[i * 3 + 1] += way[1] * by * light[i]; p[i * 3 + 2] += way[2] * by * light[i];
  };
  /** Brings the tied point of two parts together. */
  const tie = ({ a, b, at, from }: Joint) => {
    out(a, from, ra); out(b, at, rb);
    for (let k = 0; k < 3; k++) n[k] = p[a * 3 + k] + ra[k] - p[b * 3 + k] - rb[k];
    const apart = unit(n);
    if (apart < tiny) return;
    const push = -apart / (gives(a, ra, n, na) + gives(b, rb, n, nb));
    shift(a, n, push); shift(b, n, -push);
    turn(a, na, push); turn(b, nb, -push);
  };

  // How far a ball was in the floor or a wall as the body let go (a hand that lay in it): let out over a while too, not flung
  const spans = bodies.map(({ balls, center }) => balls.map(ball => ({ arm: minus([ball[0], ball[1], ball[2]], center), thick: ball[3], deep: [0, 0, 0] })));
  const reaches = spans.map(span => Math.max(...span.map(({ arm, thick }) => Math.hypot(...arm) + thick)));
  // What stops the parts: a capsule by its two ends, a block by one ball about its middle
  const cores = bodies.map(({ balls, center }) => {
    if (balls.length === 2) return { from: minus([balls[0][0], balls[0][1], balls[0][2]], center), to: minus([balls[1][0], balls[1][1], balls[1][2]], center), thick: balls[0][3] };
    const reach = [0, 1, 2].map(k => (Math.max(...balls.map(ball => ball[k])) - Math.min(...balls.map(ball => ball[k]))) / 2);
    return { from: [0, 0, 0] as Three3, to: [0, 0, 0] as Three3, thick: Math.min(...reach) };
  });
  const [oneFrom, oneTo, otherFrom, otherTo] = Array.from({ length: 4 }, () => new Float64Array(3));
  /** Keeps two parts from going into each other further than they were as the body let go. */
  const part = ([a, b]: readonly [number, number], allowed: number, measure: boolean): number => {
    const [apartX, apartY, apartZ, near] = [p[a * 3] - p[b * 3], p[a * 3 + 1] - p[b * 3 + 1], p[a * 3 + 2] - p[b * 3 + 2], reaches[a] + reaches[b]];
    if (apartX * apartX + apartY * apartY + apartZ * apartZ > near * near) return 0;
    out(a, cores[a].from, oneFrom); out(a, cores[a].to, oneTo);
    out(b, cores[b].from, otherFrom); out(b, cores[b].to, otherTo);
    let [alongOne, alongOther, joined, reachOne, reachOther] = [0, 0, 0, 0, 0];
    for (let k = 0; k < 3; k++) {
      oneFrom[k] += p[a * 3 + k]; otherFrom[k] += p[b * 3 + k];
      t1[k] = oneTo[k] + p[a * 3 + k] - oneFrom[k]; t2[k] = otherTo[k] + p[b * 3 + k] - otherFrom[k];
      t3[k] = oneFrom[k] - otherFrom[k];
      alongOne += t1[k] * t1[k]; alongOther += t2[k] * t2[k]; joined += t1[k] * t2[k];
      reachOne += t1[k] * t3[k]; reachOther += t2[k] * t3[k];
    }
    // The nearest points of the two parts' middle lines
    const square = alongOne * alongOther - joined * joined;
    let s = square > tiny ? Math.max(0, Math.min(1, (joined * reachOther - reachOne * alongOther) / square)) : 0;
    const u = alongOther > tiny ? Math.max(0, Math.min(1, (joined * s + reachOther) / alongOther)) : 0;
    s = alongOne > tiny ? Math.max(0, Math.min(1, (joined * u - reachOne) / alongOne)) : 0;
    for (let k = 0; k < 3; k++) {
      ra[k] = oneFrom[k] + t1[k] * s - p[a * 3 + k]; rb[k] = otherFrom[k] + t2[k] * u - p[b * 3 + k];
      n[k] = ra[k] + p[a * 3 + k] - rb[k] - p[b * 3 + k];
    }
    const into = cores[a].thick + cores[b].thick - unit(n);
    if (measure) return Math.max(0, into);
    if (into - allowed <= 0) return 0;
    const push = (into - allowed) / (gives(a, ra, n, na) + gives(b, rb, n, nb));
    shift(a, n, push); shift(b, n, -push);
    turn(a, na, push); turn(b, nb, -push);
    return 0;
  };
  const allowed = ragdoll.pairs.map(pair => part(pair, 0, true));

  /** The balls that touched something in this step: the part, the arm to it (three numbers), the axis and side of what it touched, how hard it was pushed, and its speed into it before. */
  const touched: { i: number, arm: Float64Array, axis: number, push: number, speed: number }[] = Array.from({ length: 160 }, () => ({ i: 0, arm: new Float64Array(3), axis: 0, push: 0, speed: 0 }));
  let touches = 0;
  /** Seconds since the start. */
  let time = 0;
  /** Keeps one ball of a part out of a floor or wall it has gone into, and from sliding along it as long as its grip holds. */
  const stop = (i: number, arm: Float64Array, axis: 0 | 1 | 2, into: number, toward: 1 | -1) => {
    if (into <= 0 || touches === touched.length) return;
    n.fill(0); n[axis] = toward;
    const speed = (v[i * 3 + axis] + cross(turning[i], arm, t2)[axis]) * toward;
    const push = into / gives(i, arm, n, na);
    shift(i, n, push); turn(i, na, push);
    const touch = touched[touches++];
    touch.i = i; touch.arm.set(arm); touch.axis = axis; touch.push = push; touch.speed = speed;
    // Where that ball was a step ago, for what it slid
    const o = i * 4;
    const [x, y, z, r] = [qWas[o], qWas[o + 1], qWas[o + 2], qWas[o + 3]];
    const [ax, ay, az, ar] = [q[o + 3] * x - q[o] * r - q[o + 1] * z + q[o + 2] * y, q[o + 3] * y - q[o + 1] * r - q[o + 2] * x + q[o] * z, q[o + 3] * z - q[o + 2] * r - q[o] * y + q[o + 1] * x, q[o + 3] * r + q[o] * x + q[o + 1] * y + q[o + 2] * z];
    const sign = ar < 0 ? -2 : 2;
    t4[0] = ax * sign; t4[1] = ay * sign; t4[2] = az * sign;
    cross(t4, arm, t2);
    for (let k = 0; k < 3; k++) move[k] = k === axis ? 0 : p[i * 3 + k] - pWas[i * 3 + k] - t2[k];
    const slid = unit(move);
    if (slid < tiny) return;
    const hold = slid / gives(i, arm, move, na);
    if (hold > push * grip) return;
    shift(i, move, -hold); turn(i, na, -hold);
  };
  const [least, highest] = [[start.walls[0], start.floor, start.walls[1]], [start.walls[2], Infinity, start.walls[3]]];
  const collide = (i: number) => {
    const [x, y, z, reach] = [p[i * 3], p[i * 3 + 1], p[i * 3 + 2], reaches[i]];
    if (y - reach > least[1] && x - reach > least[0] && z - reach > least[2] && x + reach < highest[0] && z + reach < highest[2]) return;
    const left = Math.max(0, 1 - time / eases);
    for (const { arm, thick, deep } of spans[i]) {
      out(i, arm, ra);
      for (let axis = 0 as 0 | 1 | 2; axis < 3; axis++) {
        const under = least[axis] - p[i * 3 + axis] - ra[axis] + thick - deep[axis] * left;
        const beyond = p[i * 3 + axis] + ra[axis] + thick - highest[axis] - deep[axis] * left;
        if (under <= 0 && beyond <= 0) continue;
        const side = under > 0 ? 1 : -1;
        ra[axis] -= thick * side;
        stop(i, ra, axis, Math.max(under, beyond), side);
        // The push has moved the part: where the ball is now
        out(i, arm, ra);
      }
    }
  };

  for (let i = 0; i < count; i++)
    for (const { arm, thick, deep } of spans[i]) {
      out(i, arm, ra);
      for (let axis = 0; axis < 3; axis++) deep[axis] = Math.max(0, least[axis] - p[i * 3 + axis] - ra[axis] + thick, p[i * 3 + axis] + ra[axis] + thick - highest[axis]);
    }

  const push = (i: number, way: Float64Array, by: number, turns: Float64Array) => {
    for (let k = 0; k < 3; k++) { v[i * 3 + k] += way[k] * by * light[i]; w[i * 3 + k] += turns[k] * by; }
  };
  /** The speeds the moves of a step amount to. */
  const quicken = (i: number) => {
    const o = i * 4;
    const [x, y, z, r] = [qWas[o], qWas[o + 1], qWas[o + 2], qWas[o + 3]];
    const ar = q[o + 3] * r + q[o] * x + q[o + 1] * y + q[o + 2] * z;
    const by = (ar < 0 ? -2 : 2) / every;
    w[i * 3] = (q[o] * r - q[o + 3] * x - q[o + 1] * z + q[o + 2] * y) * by;
    w[i * 3 + 1] = (q[o + 1] * r - q[o + 3] * y - q[o + 2] * x + q[o] * z) * by;
    w[i * 3 + 2] = (q[o + 2] * r - q[o + 3] * z - q[o] * y + q[o + 1] * x) * by;
    for (let k = 0; k < 3; k++) v[i * 3 + k] = (p[i * 3 + k] - pWas[i * 3 + k]) / every;
  };
  /** What a touch leaves of them: the grip's hold on what slides, and a bounce. */
  const rebound = ({ i, arm, axis, push: held, speed }: (typeof touched)[number]) => {
    cross(turning[i], arm, t2);
    for (let k = 0; k < 3; k++) move[k] = k === axis ? 0 : v[i * 3 + k] + t2[k];
    const slides = unit(move);
    if (slides > tiny) push(i, move, -Math.min(slides / gives(i, arm, move, na), (held * grip) / every), na);
    if (speed >= -bouncesFrom) return;
    n.fill(0);
    n[axis] = arm[axis] < 0 ? 1 : -1;
    const now = (v[i * 3 + axis] + cross(turning[i], arm, t2)[axis]) * n[axis];
    const wanted = -speed * bounce - now;
    if (wanted > 0) push(i, n, wanted / gives(i, arm, n, na), na);
  };
  /** What a joint takes of its two parts' turning against each other. */
  const calm = ({ a, b }: Joint) => {
    for (let k = 0; k < 3; k++) n[k] = w[b * 3 + k] - w[a * 3 + k];
    const by = unit(n) * holds;
    if (by < tiny) return;
    eased(a, n, t5);
    eased(b, n, t6);
    const share = by / (dot(n, t5) + dot(n, t6));
    for (let k = 0; k < 3; k++) { w[a * 3 + k] += t5[k] * share; w[b * 3 + k] -= t6[k] * share; }
  };

  const kept: Float32Array[] = [];
  const keep = () => {
    const now = new Float32Array(count * 7);
    for (let i = 0; i < count; i++) {
      out(i, bodies[i].center, t1);
      for (let k = 0; k < 3; k++) now[i * 7 + k] = p[i * 3 + k] - t1[k];
      for (let k = 0; k < 4; k++) now[i * 7 + 3 + k] = q[i * 4 + k];
    }
    kept.push(now);
  };
  keep();
  let [lain, quiet, still] = [0, 0, false];
  const trunk = indexOf.get('b_pelvis') ?? 0;

  /** Moves a part on by its own speed, the pull down and what the air takes. */
  const drift = (i: number, tired: number) => {
    const [slows, calms] = [(1 - bodies[i].drag[0] * every) * tired, (1 - bodies[i].drag[1] * every) * tired];
    for (let k = 0; k < 3; k++) { v[i * 3 + k] *= slows; w[i * 3 + k] *= calms; }
    v[i * 3 + 1] -= gravity * every;
    for (let k = 0; k < 3; k++) p[i * 3 + k] += v[i * 3 + k] * every;
    turn(i, turning[i], every);
  };
  /** One small step. The parts are only kept out of each other in every `other` one: they come near slowly. */
  const advance = (tired: number, other: boolean) => {
    pWas.set(p); qWas.set(q);
    touches = 0;
    for (let i = 0; i < count; i++) drift(i, tired);
    for (const joint of joints) { if (joint.hinge) bend(joint); else swivel(joint); }
    if (other) for (let i = 0; i < ragdoll.pairs.length; i++) part(ragdoll.pairs[i], allowed[i], false);
    for (const joint of joints) tie(joint);
    for (let i = 0; i < count; i++) collide(i);
    for (let i = 0; i < count; i++) quicken(i);
    for (let i = 0; i < touches; i++) rebound(touched[i]);
    for (const joint of joints) calm(joint);
    time += every;
  };
  const step = () => {
    const tired = Math.max(0, Math.min(1, (lain - tiresFrom) / (tiredBy - tiresFrom)));
    for (let i = 0; i < parts; i++) advance(1 - tired * tired * 0.12, i % 2 === 0);
    if (p[trunk * 3 + 1] < start.floor + low) lain += 1 / keptRate;
    keep();
    const [now, before] = [kept[kept.length - 1], kept[kept.length - 2]];
    let most = 0;
    for (let i = 0; i < now.length; i++) most = Math.max(most, Math.abs(now[i] - before[i]) * keptRate);
    quiet = most < stillBelow ? quiet + 1 : 0;
    still = quiet >= stillSteps || kept.length > longest * keptRate;
  };

  const between = new Float32Array(count * 7);
  return {
    at(seconds) {
      const wanted = Math.max(0, seconds) * keptRate;
      while (!still && kept.length <= Math.ceil(wanted)) step();
      const end = kept.length - 1;
      if (wanted >= end) return kept[end];
      const from = Math.floor(wanted);
      const [one, other, share] = [kept[from], kept[from + 1], wanted - from];
      for (let i = 0; i < count; i++) {
        const o = i * 7;
        // A turn and its opposite are the same: the nearer one is gone to
        const near = one[o + 3] * other[o + 3] + one[o + 4] * other[o + 4] + one[o + 5] * other[o + 5] + one[o + 6] * other[o + 6] < 0 ? -1 : 1;
        for (let k = 0; k < 7; k++) between[o + k] = one[o + k] + (other[o + k] * (k < 3 ? 1 : near) - one[o + k]) * share;
        const long = Math.hypot(between[o + 3], between[o + 4], between[o + 5], between[o + 6]);
        for (let k = 3; k < 7; k++) between[o + k] /= long;
      }
      return between;
    },
    get steps() { return kept.length - 1; },
  };
}
