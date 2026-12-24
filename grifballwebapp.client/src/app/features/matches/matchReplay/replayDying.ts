/**
 * How a Spartan dies, by the game's rules. One struck by a weapon goes limp at once, thrown from the blow. Any other
 * death is a recorded one of the game's, played from the pose they died in while what they had of speed carries them on,
 * and they go limp from it at the frame made for that, or once they have been in the air for a moment; what they held is
 * let go at a frame of its own. Limp, they are the game's ragdoll (replayBodies.ts). All of it told by the time since the death.
 */
import type { Object3D, Vector3 } from 'three';
import { bodiesFrom, Ragdoll, RagdollBody } from './replayBodies';
import { boxOfWeapon } from './replayFall';
import { mixPose, modelBones, Pose, PoseBones, PoseClip, poseOf, putPose, readPose, sampleClip } from './replayPoses';

type Three = typeof import('three');

/** A recorded death: its clip, and the seconds at which the ragdoll takes over and what they held is let go. */
export interface RecordedDeath { clip: PoseClip, ragdoll: number, drops: number }

/** What the game's own way to die needs, from the clips every Spartan shares. */
export interface DeathLibrary { bones: PoseBones, ragdoll: Ragdoll, recorded: ReadonlyMap<string, RecordedDeath> }

/** The pose a body has at a time after its death, put on its model; gives where its group is. */
export interface DyingBody { pose(seconds: number, place: Vector3): void }

/** A recorded death comes in over the pose they died in for this long, in seconds: the game's own. */
const comesIn = 2 / 15;
/** Nobody goes limp from a recorded death sooner than this, but in the air: there, once off the floor for the second. The game's own. */
const limpFrom = 0.3;
const limpInAir = 0.2;
/** Higher than this over the floor (meters), or rising faster (meters a second), they are in the air. */
const offFloor = 0.25;
const rises = 2;
/** And nobody dies rising faster than this: more is a jump of the film's. */
const risesMost = 8;
/** What the dead slow by along the floor, in meters a second a second: MEASURED on living players after a thrust. INFERRED for the dead. */
const slows = 17;
const gravity = 15.7;
/** No player goes faster than this along the floor (meters a second): more is a jump of the film's. */
const fastest = 22;
/** Slower than this (meters a second) the way they go does not choose the death. The game's own. */
const chooses = 3.05;
/** Nor does any part of them turn faster (radians a second). */
const spinsMost = 25;
/** The part of a second between the two poses a body's own speed is read from. */
const apart = 1 / 60;

/** A blow of the game's: how hard (meters a second), how much of it goes up besides, how far it reaches (meters; none for one that is not a blast). */
interface Strike { push: number, up: number, reach: number | null }
const units = 3.048;
/** The game's own numbers for a direct hit: the hammer's; a blade's or the ball's on one who hardly moves, and on one who does. */
const strikes: Record<'hammer' | 'still' | 'moving', Strike> = {
  hammer: { push: 5 * units, up: 1, reach: 3 * units },
  still: { push: 4 * units, up: 0.15, reach: 2 * units },
  moving: { push: 1.5 * units, up: 0.25, reach: null },
};
/** Slower than this (meters a second) a body is still to a blade. */
const stillTo = 0.3 * units;
/** How heavy the way of a blow is against the way from the blow to a part, in the game's own units of the blow. */
const wayOver = 3 * units;
/** How high on the body a blow lands (meters), and how far out from its middle. OURS: the film does not tell. */
const landsAt = 1.15;
const landsOut = 0.3;

/** What a blow gives each part of a body (three numbers each, meters a second): nearest the blow the most. The game's own two rules. */
export function struck(middles: ArrayLike<number>, from: readonly [number, number, number], way: readonly [number, number], { push, up, reach }: Strike): Float64Array {
  const parts = middles.length / 3;
  const out = new Float64Array(middles.length);
  const steep = Math.hypot(1, up);
  const toward = [way[0] / steep, up / steep, way[1] / steep];
  const far = Array.from({ length: parts }, (_, i) => Math.hypot(middles[i * 3] - from[0], middles[i * 3 + 1] - from[1], middles[i * 3 + 2] - from[2]));
  const [nearest, furthest] = [Math.min(...far), Math.max(...far)];
  far.forEach((distance, i) => {
    if (reach === null) {
      // A stroke: the part it hits gets all of it, those about it a share that is soon nothing
      const d = distance / units;
      const share = distance === nearest ? 1 : Math.max(0, furthest / units / 2 - d) / (2 * d * d + d / 2 + 1);
      for (let k = 0; k < 3; k++) out[i * 3 + k] = toward[k] * push * share;
      return;
    }
    if (distance >= reach) return;
    const line = [0, 1, 2].map(k => middles[i * 3 + k] - from[k] + toward[k] * wayOver);
    const long = Math.hypot(...line);
    const share = 1 - (distance - nearest) / Math.max(furthest - nearest, 1e-6);
    for (let k = 0; k < 3; k++) out[i * 3 + k] = (line[k] / long) * push * share;
  });
  return out;
}

/** The recorded death for a way of going (degrees left of the way they face) at a speed: of the soft ones, that which goes the way they went; the one forward for who stood. */
export function deathFor(recorded: ReadonlyMap<string, RecordedDeath>, root: number, speed: number, direction: number): RecordedDeath | null {
  const way = speed < chooses ? 0 : (direction * Math.PI) / 180;
  let [best, most]: [RecordedDeath | null, number] = [null, -Infinity];
  for (const [name, death] of recorded) {
    if (!name.includes(':soft:')) continue;
    const { held, moving } = death.clip;
    const track = moving.find(one => one.bone === root);
    // Where its hips' bone has got to by its end, on the ground as the file has it: ahead along x, to the left against z
    const end = track ? track.values.length - 3 : root * 3;
    const values = track ? track.values : held.places;
    const goes = values[end] * Math.cos(way) - values[end + 2] * Math.sin(way);
    if (goes > most) [best, most] = [death, goes];
  }
  return best;
}

/** How the dead go over the floor until they are limp: on from the speed they had, slowing; or through the air. */
function carried(at: readonly [number, number, number], speed: readonly [number, number, number], floor: number, flies: boolean, walls: readonly [number, number, number, number]) {
  const level = Math.hypot(speed[0], speed[2]);
  return (seconds: number, into: Vector3): Vector3 => {
    const t = flies ? seconds : Math.min(seconds, level / slows);
    const share = flies ? t : t - (slows * t * t) / 2 / Math.max(level, 1e-6);
    return into.set(
      Math.max(walls[0], Math.min(walls[2], at[0] + speed[0] * share)),
      flies ? Math.max(floor, at[1] + speed[1] * t - (gravity * t * t) / 2) : at[1],
      Math.max(walls[1], Math.min(walls[3], at[2] + speed[2] * share)));
  };
}

export interface DyingStart {
  /** The weapon that struck them down, and which way it went; null for any other death. */
  blow: { weapon: 'hammer' | 'other', way: readonly [number, number] } | null,
  /** How far apart (seconds) the two poses are that follow. */
  between: number,
  /** Puts the model as it was a moment before the death, and as it died. */
  before(): void,
  died(): void,
  /** How fast they went as they died, in the scene, by the film's last two places; and how long they had been in the air. */
  speed: readonly [number, number, number],
  aloft: number,
  floor: number,
  walls: readonly [number, number, number, number],
  /** What is in the hand. */
  weapon: Object3D | null,
  /** What comes off the body a while after they die. */
  loose?: readonly Object3D[],
  /** Whoever asked for less motion: nobody is thrown, they sink down where they stood. */
  calm: boolean,
}

/** The turn and place of each of the ragdoll's parts on a model as it stands now, seven numbers each, in the scene. */
function placesOf(THREE: Three, model: Object3D, parts: readonly Object3D[]): Float64Array {
  model.updateWorldMatrix(true, true);
  const [p, q, s] = [new THREE.Vector3(), new THREE.Quaternion(), new THREE.Vector3()];
  return Float64Array.from(parts.flatMap(part => { part.matrixWorld.decompose(p, q, s); return [...p.toArray(), ...q.toArray()]; }));
}

/** Where the middles of the parts are, three numbers each. */
function middlesOf(THREE: Three, bodies: readonly RagdollBody[], places: Float64Array): Float64Array {
  const [p, q, s] = [new THREE.Vector3(), new THREE.Quaternion(), new THREE.Vector3()];
  return Float64Array.from(bodies.flatMap((body, i) => p.fromArray(body.center).applyQuaternion(q.fromArray(places, i * 7 + 3)).add(s.fromArray(places, i * 7)).toArray()));
}

/** The speeds of the parts, six numbers each, by where they were so many seconds before. */
function goingBy(THREE: Three, bodies: readonly RagdollBody[], now: Float64Array, was: Float64Array, seconds: number): Float64Array {
  const out = new Float64Array(bodies.length * 6);
  const [here, there] = [middlesOf(THREE, bodies, now), middlesOf(THREE, bodies, was)];
  const [turned, before, axis] = [new THREE.Quaternion(), new THREE.Quaternion(), new THREE.Vector3()];
  for (let i = 0; i < bodies.length; i++) {
    for (let k = 0; k < 3; k++) out[i * 6 + k] = Math.max(-fastest, Math.min(fastest, (here[i * 3 + k] - there[i * 3 + k]) / seconds));
    turned.fromArray(now, i * 7 + 3).multiply(before.fromArray(was, i * 7 + 3).invert());
    const way = turned.w < 0 ? -1 : 1;
    axis.set(turned.x, turned.y, turned.z);
    const half = axis.length();
    axis.multiplyScalar(half > 1e-6 ? (2 * way * Math.atan2(half, turned.w * way)) / half / seconds : 0).clampLength(0, spinsMost).toArray(out, i * 6 + 3);
  }
  return out;
}

/** The speeds of the parts of one who goes limp as they die: how their limbs moved, the film's own speed for the whole, and what the blow gives each. */
function goingLimp(THREE: Three, bodies: readonly RagdollBody[], at: Float64Array, earlier: Float64Array, start: DyingStart, speed: readonly number[], feet: Vector3): Float64Array {
  if (start.calm) return new Float64Array(bodies.length * 6);
  const going = goingBy(THREE, bodies, at, earlier, start.between);
  const mean = [0, 1, 2].map(k => bodies.reduce((sum, _, i) => sum + going[i * 6 + k], 0) / bodies.length);
  const { blow } = start;
  const less = Math.hypot(...speed) < stillTo ? strikes.still : strikes.moving;
  const given = blow && struck(middlesOf(THREE, bodies, at), [feet.x - blow.way[0] * landsOut, feet.y + landsAt, feet.z - blow.way[1] * landsOut], blow.way, blow.weapon === 'hammer' ? strikes.hammer : less);
  for (let i = 0; i < bodies.length; i++) for (let k = 0; k < 3; k++) going[i * 6 + k] += speed[k] - mean[k] + (given?.[i * 3 + k] ?? 0);
  return going;
}

/** Puts a model's bones where its ragdoll has them: those that are parts of it as they lie in the scene, the others as they hung when it went limp. */
function limpModel(THREE: Three, bodies: readonly RagdollBody[], parts: readonly Object3D[], own: readonly (Object3D | null)[]) {
  const partOf = new Map(parts.map((part, i) => [part, i]));
  const hips = bodies.findIndex(body => body.bone === 'b_pelvis');
  const hung = own.filter(bone => bone !== null).map(bone => ({ bone, turn: bone.quaternion.toArray(), place: bone.position.toArray(), part: partOf.get(bone) }));
  const [p, q, s, back] = [new THREE.Vector3(), new THREE.Quaternion(), new THREE.Vector3(), new THREE.Matrix4()];
  return (now: ArrayLike<number>) => {
    hung[0]?.bone.parent?.updateWorldMatrix(true, false);
    for (const { bone, turn, place, part } of hung) {
      const over = bone.parent!.matrixWorld;
      bone.position.fromArray(place);
      bone.quaternion.fromArray(turn);
      if (part !== undefined) {
        over.decompose(p, q, s);
        bone.quaternion.fromArray(now, part * 7 + 3).premultiply(q.invert());
        if (part === hips) bone.position.fromArray(now, part * 7).applyMatrix4(back.copy(over).invert());
      }
      bone.updateMatrix();
      bone.matrixWorld.multiplyMatrices(over, bone.matrix);
    }
  };
}

/** A thing on the body: where it hangs until it is let go, then on its own way down, going as what it hung on went. `show` puts the model at a time. */
function fallingThing(THREE: Three, weapon: Object3D, model: Object3D, dropsAt: number, show: (seconds: number) => void, start: DyingStart): ((seconds: number) => void) | null {
  const thing = boxOfWeapon(THREE, weapon);
  if (!thing) return null;
  const inHand = { position: weapon.position.clone(), quaternion: weapon.quaternion.clone(), scale: weapon.scale.clone() };
  const placed = (seconds: number) => {
    show(seconds);
    model.updateWorldMatrix(true, true);
    const [spot, turn, scale] = [new THREE.Vector3(), new THREE.Quaternion(), new THREE.Vector3()];
    weapon.matrixWorld.decompose(spot, turn, scale);
    return { spot, turn, scale };
  };
  const [then, now] = [placed(dropsAt), placed(dropsAt + apart)];
  const body = looseBody(thing.size.multiply(then.scale), thing.middle.multiply(then.scale));
  const moved = now.spot.sub(then.spot).divideScalar(apart).clampLength(0, fastest);
  const fall = bodiesFrom({ bodies: [body], joints: [], hinges: [], pairs: [] },
    { places: [...then.spot.toArray(), ...then.turn.toArray()], going: [...moved.toArray(), 0, 0, 0], floor: start.floor, walls: start.walls });
  const [p, q, over, back] = [new THREE.Vector3(), new THREE.Quaternion(), new THREE.Matrix4(), new THREE.Matrix4()];
  return seconds => {
    if (seconds < dropsAt) {
      weapon.position.copy(inHand.position);
      weapon.quaternion.copy(inHand.quaternion);
      weapon.scale.copy(inHand.scale);
      return;
    }
    const lies = fall.at(seconds - dropsAt);
    weapon.parent!.updateWorldMatrix(true, false);
    back.compose(p.fromArray(lies), q.fromArray(lies, 3), then.scale).premultiply(over.copy(weapon.parent!.matrixWorld).invert()).decompose(weapon.position, weapon.quaternion, weapon.scale);
  };
}

/** When they go limp, in seconds from the death: at once from a blow or without a recorded death; else at its frame, or from the air a moment after the feet left the floor. */
function limpAfter(recorded: RecordedDeath | null, flies: boolean, aloft: number): number {
  if (!recorded) return 0;
  const limp = Math.max(limpFrom, recorded.ragdoll);
  return flies ? Math.min(limp, Math.max(0, limpInAir - aloft)) : limp;
}

/** Works out how a model dies. Null when it has not all the ragdoll's bones. */
export function dyingBody(THREE: Three, library: DeathLibrary, model: Object3D, group: Object3D, start: DyingStart): DyingBody | null {
  const { ragdoll, bones } = library;
  const parts = ragdoll.bodies.map(body => model.getObjectByName(body.bone)).filter(part => part !== undefined);
  if (parts.length < ragdoll.bodies.length) return null;
  const own = modelBones(bones, model);
  start.before();
  const earlier = placesOf(THREE, model, parts);
  start.died();
  const at = placesOf(THREE, model, parts);
  const pose = poseOf(bones.names.length);
  readPose(own, pose);
  const stood: Pose = { turns: pose.turns.slice(), places: pose.places.slice() };
  const { x, y, z } = group.position;
  const speed = start.speed.map(v => (start.calm ? 0 : Math.max(-fastest, Math.min(fastest, v)))) as [number, number, number];
  speed[1] = Math.min(risesMost, speed[1]);
  const flies = y - start.floor > offFloor || speed[1] > rises;

  // Which way they went against the way they face: the group's own yaw
  const direction = (Math.atan2(-speed[2], speed[0]) - group.rotation.y) * (180 / Math.PI);
  const recorded = start.blow || start.calm ? null : deathFor(library.recorded, bones.names.indexOf('b_pedestal'), Math.hypot(speed[0], speed[2]), direction);
  const letGo = limpAfter(recorded, flies, start.aloft);
  const path = carried([x, y, z], speed, start.floor, flies, start.walls);
  const clipPose = poseOf(bones.names.length);

  /** The model as the recorded death has it. */
  const act = ({ clip }: RecordedDeath, seconds: number) => {
    sampleClip(clip, Math.min(seconds, clip.seconds), clipPose);
    pose.turns.set(stood.turns);
    pose.places.set(stood.places);
    mixPose(pose, clipPose, Math.min(1, seconds / comesIn));
    putPose(pose, own);
    path(seconds, group.position);
  };
  let limpAt = at;
  let going: Float64Array;
  if (recorded && letGo > 0) {
    act(recorded, Math.max(0, letGo - apart));
    const was = placesOf(THREE, model, parts);
    act(recorded, letGo);
    limpAt = placesOf(THREE, model, parts);
    going = goingBy(THREE, ragdoll.bodies, limpAt, was, apart);
  } else going = goingLimp(THREE, ragdoll.bodies, at, earlier, start, speed, group.position);

  const falls = bodiesFrom(ragdoll, { places: limpAt, going, floor: start.floor, walls: start.walls });
  const lay = limpModel(THREE, ragdoll.bodies, parts, own);
  const hips = Math.max(0, ragdoll.bodies.findIndex(body => body.bone === 'b_pelvis')) * 7;
  /** How far the group's own place was from the hips' as they went limp: brought together over a second, so a camera on it does not jump. */
  const off = [group.position.x - limpAt[hips], group.position.z - limpAt[hips + 2]];
  const show = (seconds: number) => {
    if (recorded && seconds < letGo) {
      act(recorded, seconds);
      return;
    }
    const now = falls.at(seconds - letGo);
    const left = Math.max(0, 1 - (seconds - letGo));
    group.position.set(now[hips] + off[0] * left, start.floor, now[hips + 2] + off[1] * left);
    lay(now);
  };
  const held = start.weapon && fallingThing(THREE, start.weapon, model, recorded ? Math.min(recorded.drops, letGo) : 0, show, start);
  const things = [held, ...(start.loose ?? []).map(thing => fallingThing(THREE, thing, model, comesOffAfter, show, start))];

  return {
    pose(seconds, into) {
      show(Math.max(0, seconds));
      into.copy(group.position);
      for (const thing of things) thing?.(seconds);
    },
  };
}

/** How long after a death what they wear comes off, in seconds: MEASURED in a film, half of an armor ability's drops sooner than this. */
export const comesOffAfter = 55 / 60;
/** How heavy what they held is (kilograms). OURS: only how it turns depends on it. */
const looseMass = 10;
/** A weapon as a solid block of its size about its middle, in its node's own axes. */
function looseBody(size: Vector3, middle: Vector3): RagdollBody {
  const [a, b, c] = size.toArray().map(v => Math.max(Math.abs(v), 0.05));
  const round = Math.min(a, b, c) * 0.4;
  const balls = [-1, 1].flatMap(i => [-1, 1].flatMap(j => [-1, 1].map(k =>
    [middle.x + i * (a / 2 - round), middle.y + j * (b / 2 - round), middle.z + k * (c / 2 - round), round] as const)));
  const about = (one: number, other: number) => (looseMass * (one * one + other * other)) / 12;
  return { bone: 'loose', mass: looseMass, center: [middle.x, middle.y, middle.z], inertia: [about(b, c), about(a, c), about(a, b)], drag: [0, 0.5], balls };
}
