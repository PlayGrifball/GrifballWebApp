/**
 * What a Spartan's body does beyond the game's clips: the hips turned the way they run while the chest keeps to the aim,
 * the chest and head raised and lowered with it, the knees taking up a landing, and each foot kept where it came down
 * and out of the floor. Done on the model's own bones after its clips have posed them, a few turns a bone.
 */
import type { Quaternion, Vector3 } from 'three';
import { eased } from './replayMotion';

type Three = typeof import('three');
type Object3D = InstanceType<Three['Object3D']>;

/** A leg's bones, from the hip down. */
interface Leg { thigh: Object3D, calf: Object3D, foot: Object3D, toe: Object3D }

/** The bones of a model that are moved here. */
export interface BodyBones {
  pelvis: Object3D,
  spine: readonly [Object3D, Object3D, Object3D],
  head: Object3D,
  left: Leg,
  right: Leg,
  /** How the clips posed the bones that were changed since, and the pelvis's place; and whether they are changed. */
  posed: { bone: Object3D, turned: Quaternion }[],
  place: Vector3,
  changed: boolean,
}

/** What to do with a body. Lengths in meters, angles in radians, places ahead of and to the left of the body as it faces its aim. */
export interface BodyChange {
  /** The hips turned to the left of the aim. */
  turn: number,
  /** The chest and head raised (or, negative, lowered). */
  pitch: number,
  /** The hips let down by a landing. */
  dip: number,
  /** The floor's height against the body's own (0 standing, negative in the air). */
  floor: number,
  /** Where each foot's ball stands, with how firmly it is held there (0 for one that swings), and how much higher a swinging one is carried; null when nothing says. */
  left: FootPlace | null,
  right: FootPlace | null,
}
export interface FootPlace { ahead: number, left: number, hold: number, lift: number }

/** The bones of a model by their names in the game's skeleton; null for a model without them. */
export function bodyBones(model: Object3D): BodyBones | null {
  const bone = (name: string) => model.getObjectByName(name) ?? null;
  const leg = (side: 'l' | 'r'): Leg | null => {
    const [thigh, calf, foot, toe] = ['thigh', 'calf', 'foot', 'toe'].map(part => bone(`b_${side}_${part}`));
    return thigh && calf && foot && toe ? { thigh, calf, foot, toe } : null;
  };
  const [pelvis, low, middle, high, head, left, right] = [bone('b_pelvis'), bone('b_spine1'), bone('b_spine2'), bone('b_spine3'), bone('b_head'), leg('l'), leg('r')];
  if (!pelvis || !low || !middle || !high || !head || !left || !right) return null;
  const moved = [pelvis, low, middle, high, head, left.thigh, left.calf, left.foot, right.thigh, right.calf, right.foot];
  return {
    pelvis, spine: [low, middle, high], head, left, right,
    posed: moved.map(part => ({ bone: part, turned: part.quaternion.clone() })), place: pelvis.position.clone(), changed: false,
  };
}

/** Puts a body back as its clips posed it. Before the clips pose it again: the mixer writes only what its clips change, so a bone left turned would be turned twice. */
export function asPosed(bones: BodyBones): void {
  if (!bones.changed) return;
  for (const { bone, turned } of bones.posed) bone.quaternion.copy(turned);
  bones.pelvis.position.copy(bones.place);
  bones.changed = false;
}

/** The model's meters to one of its bones' units: the armature's own scale. */
const boneScale = 3.048;
/** The heights of a foot's ball and of its ankle over the floor it stands on, in the game's own standing clips. */
const ballRests = 0.042;
const ankleRests = 0.146;
/** The height of its ball over the floor (meters) up to which a foot is held where it stands, and from which it is not at all. */
const heldBelow = 0.05;
const looseFrom = 0.17;
/** A foot is led all the way to its place from this near, and not at all from this far. */
const nearStep = 0.35;
const furthestStep = 0.8;
/**
 * How much of the aim each bone from the lowest of the spine to the head has: MEASURED in the game's own poses for aiming
 * with the hammer, the sword and the ball (`aim_still_up`, `aim_still_down`): of its height, where the head follows most
 * and the chest and arms little; and of its turn against the hips.
 */
const aimRise = [0.03, 0.18, 0.3, 0.7];
const aimTurn = [0.3, 0.65, 0.8, 1];
/** The furthest the aim is followed up or down. */
const furthestRise = 1.4;

/** Makes the changes to a body: one maker for every Spartan, which keeps its scratch. */
export function bodyMover(THREE: Three): (bones: BodyBones, change: BodyChange) => void {
  const quaternion = () => new THREE.Quaternion();
  const vector = () => new THREE.Vector3();
  const [q1, q2, before, after, neck] = [quaternion(), quaternion(), quaternion(), quaternion(), quaternion()];
  const own = [quaternion(), quaternion(), quaternion(), quaternion()];
  const [thighTurn, calfTurn, footTurn] = [quaternion(), quaternion(), quaternion()];
  const [hip, knee, ankle, ball, aim, reach, hinge, step] = [vector(), vector(), vector(), vector(), vector(), vector(), vector(), vector()];
  // The skeleton's own axes, the pelvis's parent's: x ahead, y to the left, z up
  const up = new THREE.Vector3(0, 0, 1);
  const side = new THREE.Vector3(0, -1, 0);

  /** Turns the hips by `turn` and gives each bone above them its share of the aim. */
  const torso = ({ pelvis, spine, head }: BodyBones, turn: number, pitch: number) => {
    // How each bone stood before anything is turned (down the neck to the head what is between them too)
    before.copy(pelvis.quaternion);
    spine.forEach((bone, i) => own[i].copy(before.multiply(bone.quaternion)));
    neck.identity();
    for (let bone = head.parent; bone && bone !== spine[2]; bone = bone.parent) neck.premultiply(bone.quaternion);
    own[3].copy(before.multiply(neck).multiply(head.quaternion));
    pelvis.quaternion.premultiply(q1.setFromAxisAngle(up, turn));
    after.copy(pelvis.quaternion);
    [...spine, head].forEach((bone, i) => {
      if (bone === head) after.multiply(neck);
      q1.setFromAxisAngle(side, pitch * aimRise[i]).multiply(q2.setFromAxisAngle(up, turn * (1 - aimTurn[i]))).multiply(own[i]);
      bone.quaternion.copy(after.invert()).multiply(q1);
      after.copy(q1);
    });
  };

  /** Puts a leg's ankle at a place (in the pelvis's parent's axes) by bending its knee and swinging it from the hip; the foot stays as it was turned. */
  const place = (pelvisTurn: Quaternion, leg: Leg, target: Vector3) => {
    const [upper, lower] = [knee.distanceTo(hip), ankle.distanceTo(knee)];
    const far = Math.max(Math.abs(upper - lower) * 1.02, Math.min((upper + lower) * 0.999, target.distanceTo(hip)));
    const bend = (length: number) => Math.acos(Math.max(-1, Math.min(1, (upper * upper + lower * lower - length * length) / (2 * upper * lower))));
    aim.copy(knee).sub(hip);
    reach.copy(ankle).sub(knee);
    hinge.crossVectors(aim, reach);
    if (hinge.lengthSq() < 1e-10) hinge.set(0, 1, 0);
    q1.setFromAxisAngle(hinge.normalize(), bend(ankle.distanceTo(hip)) - bend(far));
    reach.applyQuaternion(q1);
    calfTurn.premultiply(q1);
    aim.copy(knee).add(reach).sub(hip).normalize();
    reach.copy(target).sub(hip).normalize();
    q2.setFromUnitVectors(aim, reach);
    thighTurn.premultiply(q2);
    calfTurn.premultiply(q2);
    leg.thigh.quaternion.copy(q1.copy(pelvisTurn).invert()).multiply(thighTurn);
    leg.calf.quaternion.copy(q1.copy(thighTurn).invert()).multiply(calfTurn);
    leg.foot.quaternion.copy(q1.copy(calfTurn).invert()).multiply(footTurn);
  };

  const stand = (pelvis: Object3D, leg: Leg, spot: FootPlace | null, floor: number, dip: number) => {
    // Down the leg from the hips as they were before the dip: the feet stay where the clip has them
    hip.copy(leg.thigh.position).applyQuaternion(pelvis.quaternion).add(pelvis.position);
    thighTurn.copy(pelvis.quaternion).multiply(leg.thigh.quaternion);
    knee.copy(leg.calf.position).applyQuaternion(thighTurn).add(hip);
    calfTurn.copy(thighTurn).multiply(leg.calf.quaternion);
    ankle.copy(leg.foot.position).applyQuaternion(calfTurn).add(knee);
    footTurn.copy(calfTurn).multiply(leg.foot.quaternion);
    ball.copy(leg.toe.position).applyQuaternion(footTurn).add(ankle);
    step.set(0, 0, 0);
    if (spot) {
      step.set(spot.ahead / boneScale - ball.x, spot.left / boneScale - ball.y, 0);
      // Only a foot at the floor is held, all the less the further it would have to go: one still coming down is led there as it lands
      const height = ball.z * boneScale - floor + dip * boneScale;
      step.multiplyScalar(spot.hold * (1 - eased(height, heldBelow, looseFrom)) * (1 - eased(step.length() * boneScale, nearStep, furthestStep)));
    }
    step.z = Math.max(dip + (spot?.lift ?? 0) / boneScale, (floor + ballRests) / boneScale - ball.z, (floor + ankleRests) / boneScale - ankle.z);
    if (step.lengthSq() < 1e-8) return;
    place(pelvis.quaternion, leg, step.add(ankle));
  };

  return (bones, { turn, pitch, dip, floor, left, right }) => {
    for (const { bone, turned } of bones.posed) turned.copy(bone.quaternion);
    bones.place.copy(bones.pelvis.position);
    bones.changed = true;
    const rise = Math.max(-furthestRise, Math.min(furthestRise, pitch));
    if (Math.abs(turn) > 1e-3 || Math.abs(rise) > 1e-3) torso(bones, turn, rise);
    const down = dip / boneScale;
    bones.pelvis.position.z -= down;
    stand(bones.pelvis, bones.left, left, floor, down);
    stand(bones.pelvis, bones.right, right, floor, down);
  };
}
