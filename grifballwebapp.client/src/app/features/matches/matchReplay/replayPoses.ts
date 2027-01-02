/**
 * A Spartan's pose as numbers: how every bone is turned and where it sits on the one it hangs from. The game's clips are
 * read into them once; a moment's pose is then a few of them mixed, and what is left of the pose before a change laid over
 * it, without a mixer to be told what plays. Nothing here keeps a time of its own.
 */
import type { AnimationClip, Object3D } from 'three';

/** The bones a set of clips poses, and how they stand at rest. */
export interface PoseBones {
  names: readonly string[],
  rest: Pose,
}

/** Four numbers a bone (its turn, w last) and three (its place), in the bones' order. */
export interface Pose { turns: Float32Array, places: Float32Array }

/** A bone's keys in a clip: a value each time of `times`. */
interface Track { bone: number, times: Float32Array, values: ArrayLike<number> }

/** A clip as it is read here. */
export interface PoseClip {
  seconds: number,
  /** The pose of the bones that never move in it (rest, for those it says nothing of). */
  held: Pose,
  turning: Track[],
  moving: Track[],
  /** The bones it says anything of. */
  posed: Uint8Array,
}

export const poseOf = (bones: number): Pose => ({ turns: new Float32Array(bones * 4), places: new Float32Array(bones * 3) });

/** The bones under a file's skeleton root, as they stand in the file. */
export function poseBones(root: Object3D): PoseBones {
  const found: Object3D[] = [];
  root.traverse(part => { if (part.name.startsWith('b_')) found.push(part); });
  const rest = poseOf(found.length);
  found.forEach((bone, i) => {
    bone.quaternion.toArray(rest.turns, i * 4);
    bone.position.toArray(rest.places, i * 3);
  });
  return { names: found.map(bone => bone.name), rest };
}

/** What a track moves of a bone, by the end of its name. */
const kinds: Partial<Record<string, { keyed: 'turning' | 'moving', column: keyof Pose, size: number }>> = {
  quaternion: { keyed: 'turning', column: 'turns', size: 4 }, position: { keyed: 'moving', column: 'places', size: 3 },
};

/** Reads a clip for those bones; `adds`: an overlay's, whose turns and moves go on top of another clip's. Three.js names a track by its bone and what it moves (`b_pelvis.quaternion`), and gives turns as plain numbers. */
export function poseClip(bones: PoseBones, clip: AnimationClip, adds = false): PoseClip {
  const at = new Map(bones.names.map((name, i) => [name, i]));
  const held = adds ? poseOf(bones.names.length) : { turns: bones.rest.turns.slice(), places: bones.rest.places.slice() };
  if (adds) for (let i = 3; i < held.turns.length; i += 4) held.turns[i] = 1;
  const read: PoseClip = { seconds: clip.duration, held, turning: [], moving: [], posed: new Uint8Array(bones.names.length) };
  for (const track of clip.tracks) {
    const dot = track.name.lastIndexOf('.');
    const kind = kinds[track.name.slice(dot + 1)];
    const bone = at.get(track.name.slice(0, dot));
    if (bone === undefined || !kind) continue;
    read.posed[bone] = 1;
    if (track.times.length > 1) read[kind.keyed].push({ bone, times: track.times, values: track.values });
    else held[kind.column].set(track.values.subarray(0, kind.size), bone * kind.size);
  }
  return read;
}

/** The key at or before a time, and how far it is from it to the next: found once for tracks with the same times. */
const key = { times: null as Float32Array | null, seconds: -1, at: 0, share: 0 };
function keyAt(times: Float32Array, seconds: number): void {
  if (key.times === times && key.seconds === seconds) return;
  key.times = times;
  key.seconds = seconds;
  const last = times.length - 2;
  // Keys are evenly apart but for the last: near where they would be, then the few steps to it
  let at = Math.max(0, Math.min(last, Math.floor((seconds / times[times.length - 1]) * (last + 1))));
  while (at > 0 && times[at] > seconds) at--;
  while (at < last && times[at + 1] <= seconds) at++;
  key.at = at;
  key.share = Math.max(0, Math.min(1, (seconds - times[at]) / (times[at + 1] - times[at])));
}

/** A clip's pose at a time, written into `into`. */
export function sampleClip(clip: PoseClip, seconds: number, into: Pose): void {
  into.turns.set(clip.held.turns);
  into.places.set(clip.held.places);
  for (const { bone, times, values } of clip.turning) {
    keyAt(times, seconds);
    const [a, b, o] = [key.at * 4, key.at * 4 + 4, bone * 4];
    const other = values[a] * values[b] + values[a + 1] * values[b + 1] + values[a + 2] * values[b + 2] + values[a + 3] * values[b + 3] < 0 ? -key.share : key.share;
    const one = 1 - key.share;
    let long = 0;
    for (let k = 0; k < 4; k++) {
      const value = values[a + k] * one + values[b + k] * other;
      into.turns[o + k] = value;
      long += value * value;
    }
    long = 1 / Math.sqrt(long);
    for (let k = 0; k < 4; k++) into.turns[o + k] *= long;
  }
  for (const { bone, times, values } of clip.moving) {
    keyAt(times, seconds);
    for (let k = 0; k < 3; k++) into.places[bone * 3 + k] = values[key.at * 3 + k] + (values[key.at * 3 + 3 + k] - values[key.at * 3 + k]) * key.share;
  }
}

/** Mixes a pose into another by a share: 0 leaves it, 1 replaces it. With `only`, just the bones it marks. */
export function mixPose(into: Pose, other: Pose, share: number, only?: Uint8Array): void {
  const [t, u] = [into.turns, other.turns];
  for (let bone = 0; bone * 4 < t.length; bone++) {
    if (only && !only[bone]) continue;
    const o = bone * 4;
    const way = t[o] * u[o] + t[o + 1] * u[o + 1] + t[o + 2] * u[o + 2] + t[o + 3] * u[o + 3] < 0 ? -share : share;
    const mine = 1 - share;
    const [x, y, z, w] = [t[o] * mine + u[o] * way, t[o + 1] * mine + u[o + 1] * way, t[o + 2] * mine + u[o + 2] * way, t[o + 3] * mine + u[o + 3] * way];
    const long = 1 / Math.sqrt(x * x + y * y + z * z + w * w);
    t[o] = x * long; t[o + 1] = y * long; t[o + 2] = z * long; t[o + 3] = w * long;
    for (let k = bone * 3; k < bone * 3 + 3; k++) into.places[k] += (other.places[k] - into.places[k]) * share;
  }
}

/**
 * What a pose was ahead of another as it gave way to it, and how fast that was changing, for each bone: the game changes
 * from one clip to the next at once, and lets this die away (its "inertialization").
 */
export interface Lag { seconds: number, turns: Float32Array, places: Float32Array }

/** Five numbers a bone or an axis: how far, how fast, when it is over, and the curve's own bend at the start. */
const lagSize = 7;

/**
 * The game's own curve for what is left of a difference after `t` seconds: `x0` at first, changing by `v0` a second, and
 * nothing, at rest, from `end` on (sooner when it is quick to close). EXACT: read in the game.
 */
export function lagCurve(x0: number, v0: number, seconds: number): { end: number, bend: number } {
  const closing = Math.min(0, v0);
  const end = closing < -1e-3 ? Math.min(seconds, (-5 * x0) / closing) : seconds;
  return { end, bend: Math.max(0, (-8 * closing * end - 20 * x0) / (end * end)) };
}
export function lagLeft(x0: number, v0: number, end: number, bend: number, t: number): number {
  if (t >= end) return 0;
  const speed = Math.min(0, v0);
  const [t2, t3] = [end * end, end * end * end];
  const a = -(bend * t2 + 6 * speed * end + 12 * x0) / (2 * t3 * t2);
  const b = (3 * bend * t2 + 16 * speed * end + 30 * x0) / (2 * t2 * t2);
  const c = -(3 * bend * t2 + 12 * speed * end + 20 * x0) / (2 * t3);
  return ((((a * t + b) * t + c) * t + bend / 2) * t + speed) * t + x0;
}

/** The turn from one bone's to another's as an axis times an angle, into `out`. */
function between(from: ArrayLike<number>, to: ArrayLike<number>, o: number, out: number[]): void {
  // from inverse times to: the turn put after `from` to come to `to`
  const [a, b, c, d] = [-from[o], -from[o + 1], -from[o + 2], from[o + 3]];
  const [x, y, z, w] = [to[o], to[o + 1], to[o + 2], to[o + 3]];
  const way = d * w - a * x - b * y - c * z < 0 ? -1 : 1;
  const [i, j, k, r] = [(d * x + a * w + b * z - c * y) * way, (d * y - a * z + b * w + c * x) * way, (d * z + a * y - b * x + c * w) * way, (d * w - a * x - b * y - c * z) * way];
  const half = Math.sqrt(i * i + j * j + k * k);
  const by = half > 1e-7 ? (2 * Math.atan2(half, r)) / half : 2;
  out[0] = i * by; out[1] = j * by; out[2] = k * by;
}

/** The lag of a change: the pose that was shown, the same a moment before, and the pose that takes over. */
export function lagOf(was: Pose, before: Pose, apart: number, now: Pose, seconds: number): Lag {
  const count = was.turns.length / 4;
  const lag: Lag = { seconds, turns: new Float32Array(count * lagSize), places: new Float32Array(count * lagSize) };
  const [first, earlier] = [[0, 0, 0], [0, 0, 0]];
  const write = (into: Float32Array, bone: number) => {
    const x0 = Math.hypot(first[0], first[1], first[2]);
    if (x0 < 1e-5) return;
    const way = first.map(v => v / x0);
    const v0 = (x0 - (earlier[0] * way[0] + earlier[1] * way[1] + earlier[2] * way[2])) / apart;
    const { end, bend } = lagCurve(x0, v0, seconds);
    into.set([...way, x0, v0, end, bend], bone * lagSize);
  };
  for (let bone = 0; bone < count; bone++) {
    between(now.turns, was.turns, bone * 4, first);
    between(now.turns, before.turns, bone * 4, earlier);
    write(lag.turns, bone);
    for (let k = 0; k < 3; k++) {
      first[k] = was.places[bone * 3 + k] - now.places[bone * 3 + k];
      earlier[k] = before.places[bone * 3 + k] - now.places[bone * 3 + k];
    }
    write(lag.places, bone);
  }
  return lag;
}

/** Lays what is left of a lag after `since` seconds over the pose that took over. */
export function addLag(into: Pose, lag: Lag, since: number): void {
  if (since >= lag.seconds) return;
  const t = into.turns;
  for (let bone = 0; bone * 4 < t.length; bone++) {
    const i = bone * lagSize;
    const turned = lag.turns;
    if (turned[i + 3] > 0) {
      const half = lagLeft(turned[i + 3], turned[i + 4], turned[i + 5], turned[i + 6], since) / 2;
      const [by, w] = [Math.sin(half), Math.cos(half)];
      const [x, y, z] = [turned[i] * by, turned[i + 1] * by, turned[i + 2] * by];
      const o = bone * 4;
      const [a, b, c, d] = [t[o], t[o + 1], t[o + 2], t[o + 3]];
      t[o] = d * x + a * w + b * z - c * y;
      t[o + 1] = d * y - a * z + b * w + c * x;
      t[o + 2] = d * z + a * y - b * x + c * w;
      t[o + 3] = d * w - a * x - b * y - c * z;
    }
    const moved = lag.places;
    if (moved[i + 3] > 0) {
      const left = lagLeft(moved[i + 3], moved[i + 4], moved[i + 5], moved[i + 6], since);
      for (let k = 0; k < 3; k++) into.places[bone * 3 + k] += moved[i + k] * left;
    }
  }
}

/** A model's own bones in a pose's order; null where it has none by that name. */
export function modelBones(bones: PoseBones, model: Object3D): (Object3D | null)[] {
  const named = new Map<string, Object3D>();
  model.traverse(part => { if (!named.has(part.name)) named.set(part.name, part); });
  const found = bones.names.map(name => named.get(name) ?? null);
  // Three.js works a bone's three angles out again at every turn it is given, which nobody reads
  // three.js has the method, its types no longer list it
  for (const bone of found) (bone?.quaternion as unknown as Watched | undefined)?._onChange(unread);
  return found;
}
const unread = (): void => undefined;
interface Watched { _onChange(callback: () => void): void }

/** Puts a model's bones as a pose has them. */
export function putPose(pose: Pose, bones: readonly (Object3D | null)[]): void {
  for (let i = 0; i < bones.length; i++) {
    const bone = bones[i];
    if (!bone) continue;
    bone.quaternion.fromArray(pose.turns, i * 4);
    bone.position.fromArray(pose.places, i * 3);
  }
}

/** Reads how a model's bones stand now. */
export function readPose(bones: readonly (Object3D | null)[], into: Pose): void {
  bones.forEach((bone, i) => {
    bone?.quaternion.toArray(into.turns, i * 4);
    bone?.position.toArray(into.places, i * 3);
  });
}

/** Turns (and moves) to put on top of a pose, of only the bones they are for: four numbers a bone and three, one set after another. */
export interface Extras { bones: readonly number[], turns: Float32Array, places: Float32Array }

/** Reads a clip of additions at some times: a set each. */
export function extrasOf(clip: PoseClip, times: readonly number[]): Extras {
  const bones = [...clip.posed.keys()].filter(bone => clip.posed[bone]);
  const made: Extras = { bones, turns: new Float32Array(bones.length * 4 * times.length), places: new Float32Array(bones.length * 3 * times.length) };
  const pose = poseOf(clip.posed.length);
  times.forEach((seconds, set) => {
    sampleClip(clip, seconds, pose);
    bones.forEach((bone, i) => {
      const way = pose.turns[bone * 4 + 3] < 0 ? -1 : 1;
      for (let k = 0; k < 4; k++) made.turns[(set * bones.length + i) * 4 + k] = pose.turns[bone * 4 + k] * way;
      for (let k = 0; k < 3; k++) made.places[(set * bones.length + i) * 3 + k] = pose.places[bone * 3 + k];
    });
  });
  return made;
}

/** Lays sets of additions over a pose, each by its share; what they lack of 1 is no addition at all. */
export function addExtras(into: Pose, extras: Extras, sets: readonly number[], shares: readonly number[]): void {
  const { bones, turns, places } = extras;
  const t = into.turns;
  let all = 0;
  for (const share of shares) all += share;
  for (let i = 0; i < bones.length; i++) {
    let [x, y, z, w] = [0, 0, 0, 1 - all];
    const place = bones[i] * 3;
    for (let j = 0; j < sets.length; j++) {
      const share = shares[j];
      if (share === 0) continue;
      const at = sets[j] * bones.length + i;
      x += turns[at * 4] * share; y += turns[at * 4 + 1] * share; z += turns[at * 4 + 2] * share; w += turns[at * 4 + 3] * share;
      into.places[place] += places[at * 3] * share; into.places[place + 1] += places[at * 3 + 1] * share; into.places[place + 2] += places[at * 3 + 2] * share;
    }
    const long = 1 / Math.sqrt(x * x + y * y + z * z + w * w);
    x *= long; y *= long; z *= long; w *= long;
    const o = bones[i] * 4;
    const [a, b, c, d] = [t[o], t[o + 1], t[o + 2], t[o + 3]];
    t[o] = d * x + a * w + b * z - c * y;
    t[o + 1] = d * y - a * z + b * w + c * x;
    t[o + 2] = d * z + a * y - b * x + c * w;
    t[o + 3] = d * w - a * x - b * y - c * z;
  }
}

/** Poses made for the ways of an aim (degrees to the left, and up), one a key of a clip: the four around a way, mixed by how near each is. */
export interface AimGrid { extras: Extras, lefts: number[], ups: number[], sets: number[] }

export function aimGrid(clip: PoseClip, aims: readonly (readonly [number, number])[], keysASecond: number): AimGrid {
  const sorted = (column: 0 | 1) => [...new Set(aims.map(aim => aim[column]))].sort((a, b) => a - b);
  const [lefts, ups] = [sorted(0), sorted(1)];
  const sets = lefts.flatMap(left => ups.map(up => Math.max(0, aims.findIndex(aim => aim[0] === left && aim[1] === up))));
  return { extras: extrasOf(clip, aims.map((_, i) => i / keysASecond)), lefts, ups, sets };
}

/** Where a value falls between the numbers of a list: the one before it and how far it is to the next, held at both ends. */
function amid(list: readonly number[], value: number): [number, number] {
  if (list.length < 2 || value <= list[0]) return [0, 0];
  let at = 0;
  while (at < list.length - 2 && list[at + 1] <= value) at++;
  return [at, Math.min(1, (value - list[at]) / (list[at + 1] - list[at]))];
}

/** Lays the pose for an aim over a pose, by a share. */
export function addAim(into: Pose, grid: AimGrid, left: number, up: number, share: number): void {
  const { lefts, ups, sets } = grid;
  const [[l, across], [u, along]] = [amid(lefts, left), amid(ups, up)];
  const at = (i: number, j: number) => sets[Math.min(i, lefts.length - 1) * ups.length + Math.min(j, ups.length - 1)];
  addExtras(into, grid.extras, [at(l, u), at(l, u + 1), at(l + 1, u), at(l + 1, u + 1)],
    [(1 - across) * (1 - along) * share, (1 - across) * along * share, across * (1 - along) * share, across * along * share]);
}
