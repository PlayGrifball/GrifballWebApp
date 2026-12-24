/**
 * A Spartan's body falling: its joints read off the pose it died in (replayRagdoll.ts lets them fall), and its bones
 * turned to follow them; the weapon out of its hand and on its own way down.
 */
import type { Box3, Matrix4, Quaternion, Vector3 } from 'three';
import { Blow } from './replayDeath';
import { Dropped, Fall, fallFrom, fallJoints } from './replayRagdoll';

type Three = typeof import('three');
type Object3D = InstanceType<Three['Object3D']>;
type Mesh = InstanceType<Three['Mesh']>;

/** How each of a model's parts below its hips' parent is held: put back when the body rises again. */
export interface HeldPose { part: Object3D, position: Vector3, quaternion: Quaternion, scale: Vector3, visible: boolean | null }

/** How a model holds every bone and weapon now, and which of its weapons are seen. */
export function heldPose(model: Object3D, weapons: readonly Object3D[]): HeldPose[] {
  const held: HeldPose[] = [];
  model.traverse(part => {
    held.push({ part, position: part.position.clone(), quaternion: part.quaternion.clone(), scale: part.scale.clone(), visible: weapons.includes(part) ? part.visible : null });
  });
  return held;
}

export function holdPose(held: readonly HeldPose[]): void {
  for (const { part, position, quaternion, scale, visible } of held) {
    part.position.copy(position);
    part.quaternion.copy(quaternion);
    part.scale.copy(scale);
    if (visible !== null) part.visible = visible;
  }
}

/** Where a model's joints are in the scene, three numbers each in `fallJoints` order; null for a model without them all. */
export function jointsOf(THREE: Three, model: Object3D): Float64Array | null {
  model.updateWorldMatrix(true, true);
  const out = new Float64Array(fallJoints.length * 3);
  const at = new THREE.Vector3();
  for (let i = 0; i < fallJoints.length; i++) {
    const joint = model.getObjectByName(fallJoints[i]);
    if (!joint) return null;
    at.setFromMatrixPosition(joint.matrixWorld).toArray(out, i * 3);
  }
  return out;
}

/** The speeds of joints that were somewhere else `seconds` before, with a blow added: what turns them turns them about their middle. */
export function goingBy(at: ArrayLike<number>, before: ArrayLike<number>, seconds: number, blow: Blow): Float64Array {
  const out = new Float64Array(at.length);
  const joints = at.length / 3;
  const middle = [0, 0, 0];
  for (let i = 0; i < at.length; i++) middle[i % 3] += at[i] / joints;
  const { push, spin } = blow;
  const own = Float64Array.from(at, (place, i) => Math.max(-fastest, Math.min(fastest, (place - before[i]) / seconds)));
  // The body as a whole goes no faster than the film's players ever do on their last tick: two blows at once do not fling it out of sight
  const whole = [0, 0, 0];
  for (let i = 0; i < at.length; i++) whole[i % 3] += own[i] / joints;
  const level = Math.hypot(whole[0] + push[0], whole[2] + push[2]);
  const hold = Math.min(1, levelMost / Math.max(level, 1e-6));
  const less = [(whole[0] + push[0]) * (hold - 1), Math.min(0, riseMost - whole[1] - push[1]), (whole[2] + push[2]) * (hold - 1)];
  for (let i = 0; i < joints; i++) {
    const [x, y, z] = [at[i * 3] - middle[0], at[i * 3 + 1] - middle[1], at[i * 3 + 2] - middle[2]];
    const turned = [spin[1] * z - spin[2] * y, spin[2] * x - spin[0] * z, spin[0] * y - spin[1] * x];
    for (let axis = 0; axis < 3; axis++) out[i * 3 + axis] = own[i * 3 + axis] + push[axis] + turned[axis] + less[axis];
  }
  return out;
}
/** How high (meters) fingers lie on the floor. */
const fingersRest = 0.035;
/** No joint of a living player goes faster (meters a second): more is a jump of the film's. */
const fastest = 22;
/** The most a body is flung along the floor and up, in meters a second: nine in ten of the film's dying players go slower. */
const levelMost = 22;
const riseMost = 8;

/** The box a weapon fills in its node's own axes, whatever its scale now (it is nothing until the weapon is shown); null for a node with nothing drawn. */
function boxOf(THREE: Three, node: Object3D): Box3 | null {
  const box = new THREE.Box3();
  const own = new THREE.Box3();
  const within = (part: Object3D, toNode: Matrix4) => {
    const mesh = part as Mesh;
    if (mesh.isMesh) {
      if (!mesh.geometry.boundingBox) mesh.geometry.computeBoundingBox();
      box.union(own.copy(mesh.geometry.boundingBox!).applyMatrix4(toNode));
    }
    for (const child of part.children) {
      child.updateMatrix();
      within(child, new THREE.Matrix4().multiplyMatrices(toNode, child.matrix));
    }
  };
  within(node, new THREE.Matrix4());
  return box.isEmpty() ? null : box;
}

/** How big a weapon is and where its middle is, in its node's own axes; null for a node with nothing drawn. */
export function boxOfWeapon(THREE: Three, node: Object3D): { size: Vector3, middle: Vector3 } | null {
  const box = (node.userData['falls'] ?? boxOf(THREE, node)) as Box3 | null;
  return box && { size: box.getSize(new THREE.Vector3()), middle: box.getCenter(new THREE.Vector3()) };
}

/** Measures a weapon for its fall. As its model comes: its meshes may be drawn from elsewhere later. */
export function measureWeapon(THREE: Three, node: Object3D): void {
  node.userData['falls'] = boxOf(THREE, node);
}

/** The two ends of a weapon's node and a point to its side in the scene, with how thick it is there; null for a node with nothing drawn. */
export function droppedOf(THREE: Three, node: Object3D): Dropped | null {
  const box = (node.userData['falls'] ?? boxOf(THREE, node)) as Box3 | null;
  if (!box) return null;
  node.updateWorldMatrix(true, false);
  const [size, middle] = [box.getSize(new THREE.Vector3()), box.getCenter(new THREE.Vector3())];
  const [long, wide, thin] = [0, 1, 2].sort((one, other) => size.getComponent(other) - size.getComponent(one));
  const scale = node.getWorldScale(new THREE.Vector3()).x;
  const point = (axis: number, share: number) => {
    const at = middle.clone();
    at.setComponent(axis, at.getComponent(axis) + size.getComponent(axis) * share);
    return at.applyMatrix4(node.matrixWorld).toArray();
  };
  const rests = Math.max(0.03, size.getComponent(thin) * scale * 0.4);
  return { points: [...point(long, 0.46), ...point(long, -0.46), ...point(wide, 0.35)], thick: [rests, rests, rests] };
}

/** A body on its way down: moves a model's bones to where it is at a time after the death. */
export interface FallingBody {
  /** Puts the model as the body is so many seconds after the death; gives where its hips are in the scene. */
  pose(seconds: number): Vector3,
  readonly fall: Fall,
}

/** The bones that follow each stretch between two joints, down each limb: the bone, the joint it is at and the one it points to. */
const limbs: readonly (readonly [bone: number, from: number, to: number, holder: 'chest' | 'hips' | number])[] = [
  [2, 1, 2, 'chest'],
  [3, 3, 5, 'chest'], [4, 4, 6, 'chest'], [5, 5, 7, 3], [6, 6, 8, 4],
  [9, 9, 11, 'hips'], [10, 10, 12, 'hips'], [11, 11, 13, 9], [12, 12, 14, 10], [13, 13, 15, 11], [14, 14, 16, 12],
];

/**
 * Lets a model fall from the pose it is in, its joints at `at` going `going`. The model's group must stand still from
 * then on: every bone is placed in the scene. `weapon` is the node in its hand, when it holds one.
 */
export function fallingBody(THREE: Three, model: Object3D, start: { at: Float64Array, going: Float64Array, floor: number, walls: readonly [number, number, number, number] }, weapon: Object3D | null): FallingBody {
  const bones = fallJoints.map(name => model.getObjectByName(name) as Object3D);
  const [low, middle, high] = ['b_spine1', 'b_spine2', 'b_spine3'].map(name => model.getObjectByName(name) ?? null);
  const clavicles = ['b_l_clav', 'b_r_clav'].map(name => model.getObjectByName(name)).filter(bone => bone !== undefined);
  const hips = bones[0];
  model.updateWorldMatrix(true, true);
  const dropped = weapon ? droppedOf(THREE, weapon) : null;
  const fall = fallFrom({ ...start, dropped });

  const point = (points: ArrayLike<number>, i: number, into: Vector3) => into.set(points[i * 3], points[i * 3 + 1], points[i * 3 + 2]);
  const [p, q, r, across, along, out] = Array.from({ length: 6 }, () => new THREE.Vector3());
  const basis = new THREE.Matrix4();
  /** How a frame stands whose side runs from one point to another and whose length runs from a third to a fourth. */
  const frame = (points: ArrayLike<number>, left: number, right: number, from: number, to: number, into: Quaternion) => {
    along.subVectors(point(points, to, p), point(points, from, q)).normalize();
    across.subVectors(point(points, right, p), point(points, left, q));
    across.addScaledVector(along, -across.dot(along)).normalize();
    out.crossVectors(across, along);
    return into.setFromRotationMatrix(basis.makeBasis(across, along, out));
  };
  const turned = (points: ArrayLike<number>, frames: readonly [number, number, number, number], first: Quaternion, into: Quaternion) =>
    frame(points, ...frames, into).multiply(scratch.copy(first).invert());

  const scratch = new THREE.Quaternion();
  const holder = new THREE.Quaternion();
  const shared = new THREE.Quaternion();
  const between: Object3D[] = [];
  const world = (bone: Object3D) => bone.getWorldQuaternion(new THREE.Quaternion());
  const chestFrame = [3, 4, 0, 1] as const;
  const hipFrame = [9, 10, 0, 1] as const;
  const firstChest = frame(start.at, ...chestFrame, new THREE.Quaternion());
  const firstHips = frame(start.at, ...hipFrame, new THREE.Quaternion());
  const stood = new Map([...bones, low, middle, high, ...clavicles].filter(bone => bone !== null).map(bone => [bone, world(bone)]));
  const firstWay = limbs.map(([, from, to]) => point(start.at, to, new THREE.Vector3()).sub(point(start.at, from, q)).normalize());
  const [chest, seat] = [new THREE.Quaternion(), new THREE.Quaternion()];
  const trunk = { chest, hips: seat };
  const turns = limbs.map(() => new THREE.Quaternion());
  const turnOf = new Map(limbs.map(([bone], i) => [bone, turns[i]]));
  const back = new THREE.Matrix4();
  /** Each hand, the arm that carries it, and the way its fingers pointed. */
  const hands = [[7, 5], [8, 6]].map(([hand, arm]) => {
    const finger = model.getObjectByName(`b_${hand === 7 ? 'l' : 'r'}_middle3`);
    const way = finger ? finger.getWorldPosition(new THREE.Vector3()).sub(point(start.at, hand, q)) : new THREE.Vector3();
    return { hand, arm, long: way.length(), way: way.normalize() };
  }).filter(({ long }) => long > 0);

  /** Turns a bone so that it stands in the scene as it did at the death, turned by so much. Its parents must stand already. */
  const stand = (bone: Object3D | null, by: Quaternion) => {
    if (!bone?.parent) return;
    holder.setFromRotationMatrix(basis.extractRotation(bone.parent.matrixWorld)).invert();
    bone.quaternion.copy(holder).multiply(by).multiply(stood.get(bone)!);
    bone.updateMatrix();
    bone.matrixWorld.multiplyMatrices(bone.parent.matrixWorld, bone.matrix);
  };

  const joints = fallJoints.length;
  const weaponFirst = dropped ? new THREE.Quaternion() : null;
  const weaponFrame = (points: ArrayLike<number>, first: number, into: Quaternion) => frame(points, first, first + 2, first, first + 1, into);
  const weaponStood = { turn: new THREE.Quaternion(), offset: new THREE.Vector3(), scale: new THREE.Vector3() };
  if (weapon && dropped) {
    weaponFrame(dropped.points, 0, weaponFirst!);
    weapon.matrixWorld.decompose(weaponStood.offset, weaponStood.turn, weaponStood.scale);
    weaponStood.offset.sub(point(dropped.points, 0, q));
  }
  const layWeapon = (points: ArrayLike<number>) => {
    if (!weapon?.parent || !weaponFirst) return;
    weapon.parent.updateWorldMatrix(true, false);
    const by = weaponFrame(points, joints, shared).multiply(scratch.copy(weaponFirst).invert());
    r.copy(weaponStood.offset).applyQuaternion(by).add(point(points, joints, q));
    basis.compose(r, scratch.copy(by).multiply(weaponStood.turn), weaponStood.scale);
    back.copy(weapon.parent.matrixWorld).invert().multiply(basis).decompose(weapon.position, weapon.quaternion, weapon.scale);
  };

  const at = new THREE.Vector3();
  return {
    fall,
    pose(seconds) {
      const points = fall.at(seconds);
      turned(points, chestFrame, firstChest, chest);
      turned(points, hipFrame, firstHips, seat);
      point(points, 0, at);
      hips.parent!.updateWorldMatrix(true, false);
      hips.position.copy(at).applyMatrix4(back.copy(hips.parent!.matrixWorld).invert());
      stand(hips, seat);
      // The spine shares the turn between the hips and the chest
      stand(low, shared.copy(seat).slerp(chest, 0.34));
      stand(middle, shared.copy(seat).slerp(chest, 0.67));
      stand(high, chest);
      for (const clavicle of clavicles) stand(clavicle, chest);
      stand(bones[1], chest);
      limbs.forEach(([bone, from, to, held], i) => {
        const carried = typeof held === 'number' ? turnOf.get(held)! : trunk[held];
        // Carried by what holds it, then swung the shortest way to where its next joint is
        p.copy(firstWay[i]).applyQuaternion(carried);
        r.set(points[to * 3] - points[from * 3], points[to * 3 + 1] - points[from * 3 + 1], points[to * 3 + 2] - points[from * 3 + 2]).normalize();
        turns[i].setFromUnitVectors(p, r).multiply(carried);
        for (let up = bones[bone].parent; up && !stood.has(up); up = up.parent) between.push(up);
        while (between.length > 0) between.pop()!.updateWorldMatrix(false, false);
        stand(bones[bone], turns[i]);
      });
      // Fingers lie on the floor, not in it
      for (const { hand, arm, long, way } of hands) {
        const carried = turnOf.get(arm)!;
        stand(bones[hand], carried);
        const least = (start.floor + fingersRest - bones[hand].matrixWorld.elements[13]) / long;
        p.copy(way).applyQuaternion(carried);
        if (p.y < least) stand(bones[hand], shared.setFromUnitVectors(p, r.copy(p).setY(Math.min(1, least)).normalize()).multiply(carried));
      }
      layWeapon(points);
      return at;
    },
  };
}
