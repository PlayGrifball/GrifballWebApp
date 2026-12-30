/**
 * Spartans posed by hand: while the film stands, a hand, a foot, an elbow, a knee, the hips, the chest or the head of one is dragged where it is wanted, and
 * the bones between follow. A pose belongs to its moment: the film plays into it over half a second and out of it again, as the match's Blender file does
 * where a stretch was changed. The bones are the game's own, whatever has posed them before (replayPoser.ts, replayBody.ts). Kept for the visit alone.
 */
import type { Object3D, Quaternion, Vector3 } from 'three';

type Three = typeof import('three');

/** What can be dragged. */
export type PoseHandle = 'head' | 'chest' | 'hips' | 'leftElbow' | 'rightElbow' | 'leftHand' | 'rightHand' | 'leftKnee' | 'rightKnee' | 'leftFoot' | 'rightFoot';
export const poseHandles: readonly { handle: PoseHandle, name: string }[] = [
  { handle: 'head', name: 'Head' }, { handle: 'chest', name: 'Chest' }, { handle: 'hips', name: 'Hips' },
  { handle: 'leftElbow', name: 'Left elbow' }, { handle: 'rightElbow', name: 'Right elbow' }, { handle: 'leftHand', name: 'Left hand' }, { handle: 'rightHand', name: 'Right hand' },
  { handle: 'leftKnee', name: 'Left knee' }, { handle: 'rightKnee', name: 'Right knee' }, { handle: 'leftFoot', name: 'Left foot' }, { handle: 'rightFoot', name: 'Right foot' },
];

/** The film goes into a pose, and out of it, over so many seconds. */
export const poseEases = 0.5;
/** Moments nearer each other than this (seconds) are one: a pose made there is changed, not another made beside it. */
const sameMoment = 0.05;
/** How far a pixel of a drag turns what is turned and not moved (the head, the chest, a hand or foot with Shift), in radians. */
const turnPerPixel = 0.01;

const limbs = { leftArm: ['b_l_upperarm', 'b_l_forearm', 'b_l_hand'], rightArm: ['b_r_upperarm', 'b_r_forearm', 'b_r_hand'], leftLeg: ['b_l_thigh', 'b_l_calf', 'b_l_foot'], rightLeg: ['b_r_thigh', 'b_r_calf', 'b_r_foot'] } as const;
type Limb = keyof typeof limbs;
const spine = ['b_spine1', 'b_spine2', 'b_spine3'] as const;
const partOf = { middle: 1, end: 2 } as const;
/** What each handle has hold of: the end or the middle of a limb, or a bone by itself. */
const holds: Record<PoseHandle, { limb: Limb, part: 'end' | 'middle' } | { bone: string }> = {
  head: { bone: 'b_head' }, chest: { bone: 'b_spine3' }, hips: { bone: 'b_pelvis' },
  leftElbow: { limb: 'leftArm', part: 'middle' }, rightElbow: { limb: 'rightArm', part: 'middle' }, leftHand: { limb: 'leftArm', part: 'end' }, rightHand: { limb: 'rightArm', part: 'end' },
  leftKnee: { limb: 'leftLeg', part: 'middle' }, rightKnee: { limb: 'rightLeg', part: 'middle' }, leftFoot: { limb: 'leftLeg', part: 'end' }, rightFoot: { limb: 'rightLeg', part: 'end' },
};
const names = ['b_pelvis', ...spine, 'b_head', ...Object.values(limbs).flat()];

/** A model's bones that are posed, in the order of `names`. */
export type PosedBones = readonly Object3D[];
/** The bones of a model that are posed by hand; null for one without them all. */
export function posedBones(model: Object3D): PosedBones | null {
  const found = names.map(name => model.getObjectByName(name));
  return found.every(bone => bone !== undefined) ? found : null;
}

/** Bones as they stood at a moment: how each is turned, and where the hips are. */
interface Stand { turns: Quaternion[], hips: Vector3 }
interface Kept extends Stand { tick: number }

/** How much of a pose there is so many seconds from its moment. */
export function poseShare(seconds: number): number {
  const left = Math.max(0, 1 - Math.abs(seconds) / poseEases);
  return left * left * (3 - 2 * left);
}

/** How a thing is dragged: so far in the scene, and what turns it if it is turned: about the upright and about the view's side, in pixels across and down. */
export interface Drag { by: Vector3, across: number, down: number, side: Vector3, turns: boolean }

/** The poses made by hand in a replay, and the bones they are put on. */
export function handPoses(THREE: Three, tickRate: number) {
  const poses = new Map<number, Kept[]>(), before = new Map<number, { bones: PosedBones, stand: Stand }>();
  const [place, turned, parent] = [new THREE.Vector3(), new THREE.Quaternion(), new THREE.Quaternion()];
  const standOf = (bones: PosedBones): Stand => ({ turns: bones.map(bone => bone.quaternion.clone()), hips: bones[0].position.clone() });
  const bone = (bones: PosedBones, name: string) => bones[names.indexOf(name)];
  const at = (of: Object3D) => of.getWorldPosition(new THREE.Vector3());

  /** Turns a bone in the scene, and what hangs on it with it. */
  const turn = (of: Object3D, by: Quaternion) => {
    of.parent!.getWorldQuaternion(parent);
    of.getWorldQuaternion(turned).premultiply(by);
    of.quaternion.copy(parent.invert()).multiply(turned);
    of.updateWorldMatrix(false, true);
  };
  const about = (axis: Vector3, angle: number) => new THREE.Quaternion().setFromAxisAngle(axis, angle);

  /** Bends a limb so that its end comes to a place, or as near as it reaches; the middle stays on its side. */
  const reach = ([upper, lower, last]: readonly Object3D[], to: Vector3) => {
    const [root, middle, tip] = [at(upper), at(lower), at(last)];
    const [first, second] = [middle.distanceTo(root), tip.distanceTo(middle)];
    const angle = (far: number) => Math.acos(THREE.MathUtils.clamp((first * first + second * second - far * far) / (2 * first * second), -1, 1));
    const far = THREE.MathUtils.clamp(to.distanceTo(root), Math.abs(first - second) * 1.02, (first + second) * 0.999);
    const hinge = middle.clone().sub(root).cross(tip.clone().sub(middle));
    if (hinge.lengthSq() < 1e-10) hinge.set(0, 0, 1).applyQuaternion(lower.getWorldQuaternion(turned));
    turn(lower, about(hinge.normalize(), angle(tip.distanceTo(root)) - angle(far)));
    turn(upper, new THREE.Quaternion().setFromUnitVectors(at(last).sub(root).normalize(), to.clone().sub(root).normalize()));
  };
  /** Swings a limb's middle about the line between its ends, as near to a place as that brings it. */
  const swing = ([upper, lower, last]: readonly Object3D[], to: Vector3) => {
    const root = at(upper), line = at(last).sub(root).normalize();
    const from = at(lower).sub(root).projectOnPlane(line), way = to.clone().sub(root).projectOnPlane(line);
    if (from.lengthSq() < 1e-8 || way.lengthSq() < 1e-8) return;
    const angle = Math.atan2(line.dot(from.clone().cross(way)), from.dot(way));
    turn(upper, about(line, angle));
  };
  const turnedBy = ({ across, down, side }: Drag, share = 1) => about(new THREE.Vector3(0, 1, 0), across * turnPerPixel * share).multiply(about(side, down * turnPerPixel * share));

  const move = (bones: PosedBones, handle: PoseHandle, drag: Drag) => {
    const held = holds[handle];
    if ('limb' in held) {
      const limb = limbs[held.limb].map(name => bone(bones, name)), last = limb[2];
      if (held.part === 'middle') swing(limb, at(limb[1]).add(drag.by));
      else if (drag.turns) turn(last, turnedBy(drag));
      else {
        // A foot stays turned as it was to the floor; a hand goes with its arm
        const was = last.getWorldQuaternion(new THREE.Quaternion());
        reach(limb, at(last).add(drag.by));
        if (held.limb.endsWith('Leg')) turn(last, was.multiply(last.getWorldQuaternion(turned).invert()));
      }
    } else if (handle === 'hips') {
      // The feet stay where they stand
      const feet = (['leftLeg', 'rightLeg'] as const).map(name => limbs[name].map(part => bone(bones, part))).map(leg => ({ leg, to: at(leg[2]), was: leg[2].getWorldQuaternion(new THREE.Quaternion()) }));
      const hips = bones[0];
      hips.position.copy(hips.parent!.worldToLocal(at(hips).add(drag.by)));
      hips.updateWorldMatrix(false, true);
      for (const { leg, to, was } of feet) {
        reach(leg, to);
        turn(leg[2], was.multiply(leg[2].getWorldQuaternion(turned).invert()));
      }
    } else if (handle === 'chest') for (const name of spine) turn(bone(bones, name), turnedBy(drag, 1 / spine.length));
    else turn(bone(bones, held.bone), turnedBy(drag));
  };

  const nearby = (player: number, tick: number) => poses.get(player)?.find(pose => Math.abs(pose.tick - tick) <= sameMoment * tickRate);
  return {
    /** Puts a player's bones back as they were before a pose was put on them: before anything poses them anew. */
    off(player: number) {
      const had = before.get(player);
      if (!had) return;
      had.bones.forEach((one, i) => one.quaternion.copy(had.stand.turns[i]));
      had.bones[0].position.copy(had.stand.hips);
      before.delete(player);
    },
    /** Puts what there is of a player's poses at a tick on their bones, which stand as the film has them. */
    on(player: number, bones: PosedBones, tick: number) {
      const now = (poses.get(player) ?? []).map(pose => ({ pose, share: poseShare((pose.tick - tick) / tickRate) })).filter(({ share }) => share > 0);
      if (now.length === 0) return;
      before.set(player, { bones, stand: standOf(bones) });
      for (const { pose, share } of now) {
        bones.forEach((one, i) => one.quaternion.slerp(pose.turns[i], share));
        bones[0].position.lerp(pose.hips, share);
      }
    },
    /** Drags a player's handle at a tick; how they stand then is their pose there from now on. */
    drag(player: number, bones: PosedBones, tick: number, handle: PoseHandle, drag: Drag) {
      bones[0].updateWorldMatrix(true, true);
      if (!before.has(player)) before.set(player, { bones, stand: standOf(bones) });
      move(bones, handle, drag);
      const own = poses.get(player) ?? [];
      const pose = { tick, ...standOf(bones) };
      const near = nearby(player, tick);
      poses.set(player, [...own.filter(one => one !== near), pose].sort((a, b) => a.tick - b.tick));
    },
    /** Where a handle is, in the scene. */
    place(bones: PosedBones, handle: PoseHandle, out: Vector3): Vector3 {
      const held = holds[handle];
      const of = bone(bones, 'limb' in held ? limbs[held.limb][partOf[held.part]] : held.bone);
      of.updateWorldMatrix(true, false);
      out.setFromMatrixPosition(of.matrixWorld);
      // The head's bone is where the neck ends: its handle is in the helmet
      return handle === 'head' ? out.add(place.set(0, 0.12, 0)) : out;
    },
    /** Whether a player has a pose made at a tick. */
    has: (player: number, tick: number) => nearby(player, tick) !== undefined,
    /** Lets go of a player's pose at a tick, or of all there are. */
    clear(player?: number, tick?: number) {
      if (player === undefined || tick === undefined) {
        poses.clear();
        return;
      }
      const near = nearby(player, tick);
      poses.set(player, (poses.get(player) ?? []).filter(one => one !== near));
    },
    /** Lets go of what is kept of a player's bones: their model goes. */
    forget(player: number) { before.delete(player); },
    /** How many poses there are. */
    count: () => [...poses.values()].reduce((sum, own) => sum + own.length, 0),
  };
}
export type HandPoses = ReturnType<typeof handPoses>;
