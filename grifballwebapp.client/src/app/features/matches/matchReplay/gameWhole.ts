/**
 * A Spartan's shape in one piece, for the drawings that need no more of it. Its armor comes in parts, one for each of
 * the game's coatings (28 of a body, 4 of a hammer), and each is a drawing of its own wherever it is lit. Its depth, its
 * normals and its shadow are the same whatever its color: there the parts of one holder and one skeleton are drawn as
 * one mesh, made of the very corners they have.
 *
 * The shape hangs beside its parts, so it moves, scales and hides as they do. No camera sees it: it is on the movers'
 * layer alone, which the sun's maps take, and the contact shading takes it in its parts' place (`shapeOf`).
 */
import { MOVER_LAYER } from './gameShadowKeep';

type Three = typeof import('three');
type Object3D = InstanceType<Three['Object3D']>;
type Mesh = InstanceType<Three['Mesh']>;
type SkinnedMesh = InstanceType<Three['SkinnedMesh']>;
type Geometry = Mesh['geometry'];
type Attribute = InstanceType<Three['BufferAttribute']>;
type Numbers = Float32Array | Int8Array | Int16Array | Uint8Array | Uint16Array;

const shapes = new WeakMap<Object3D, Mesh>();
/** The shape a part is drawn in, when it is in one. */
export const shapeOf = (part: Object3D): Mesh | undefined => shapes.get(part);
/** Has a part drawn in another shape from now on (a crowd's, replayCrowd.ts), or in none. */
export const setShape = (part: Object3D, shape: Mesh | undefined): void => {
  if (shape) shapes.set(part, shape);
  else shapes.delete(part);
};
/** Whether a mesh is such a shape. */
export const isShape = (part: Object3D): boolean => part.name === SHAPE;
export const SHAPE = 'whole-shape';

/** What a shape has of its parts' corners. */
const KEPT = ['position', 'normal', 'skinIndex', 'skinWeight'];

/** One attribute of all the parts, one after another, its numbers as they are; null when the parts keep it differently. */
function gathered(THREE: Three, all: readonly Attribute[]): Attribute | null {
  const [first] = all, Kind = first.array.constructor as new (length: number) => Numbers;
  if (all.some(a => a.array.constructor !== Kind || a.itemSize !== first.itemSize || a.normalized !== first.normalized)) return null;
  const out = new Kind(all.reduce((sum, a) => sum + a.count, 0) * first.itemSize);
  let to = 0;
  for (const attribute of all) {
    // A part's own numbers may stand in a longer row (padded to four bytes)
    const row = attribute as Attribute & { data?: { array: Numbers, stride: number }, offset?: number };
    const from = row.data?.array ?? (attribute.array as Numbers), stride = row.data?.stride ?? attribute.itemSize, start = row.offset ?? 0;
    for (let corner = 0; corner < attribute.count; corner++)
      for (let k = 0; k < attribute.itemSize; k++) out[to++] = from[start + corner * stride + k];
  }
  return new THREE.BufferAttribute(out, first.itemSize, first.normalized);
}

/** The parts' corners and triangles in one geometry; null when they cannot be. */
export function joined(THREE: Three, parts: readonly Geometry[]): Geometry | null {
  const [first] = parts, made = new THREE.BufferGeometry();
  if (parts.some(part => !part.index || Object.keys(part.morphAttributes).length > 0)) return null;
  for (const name of KEPT) {
    const has = parts.filter(part => part.hasAttribute(name)).length;
    if (has === 0) continue;
    const all = has === parts.length ? gathered(THREE, parts.map(part => part.getAttribute(name) as Attribute)) : null;
    if (!all) return null;
    made.setAttribute(name, all);
  }
  const corners: number[] = [];
  let before = 0;
  for (const part of parts) {
    const index = part.index!;
    for (let i = 0; i < index.count; i++) corners.push(before + index.getX(i));
    before += part.getAttribute('position').count;
  }
  made.setIndex(corners);
  return first.hasAttribute('position') ? made : null;
}

/** Whether a part is a light model's weapon's (its marked node: replayHeld.ts). An unmarked model's weapons are shown and hidden part by part, so theirs stay apart. */
const inWeapon = (part: Object3D): boolean => {
  for (let holder = part.parent; holder; holder = holder.parent) if (typeof holder.userData['weapon'] === 'string') return true;
  return false;
};

/**
 * Gives the parts under `root` that cast a moving shadow (castMoving) a shape where two or more share their holder, their
 * place and their skeleton. How many shapes were made. They are let go of with the model.
 */
export function joinShapes(THREE: Three, root: Object3D): number {
  root.updateMatrixWorld(true);
  const groups = new Map<string, Mesh[]>();
  root.traverse(part => {
    const mesh = part as Mesh & { skeleton?: { uuid: string } };
    if (!mesh.isMesh || !mesh.parent || !mesh.layers.isEnabled(MOVER_LAYER) || shapes.has(mesh) || !(mesh.skeleton || inWeapon(mesh))) return;
    const same = [mesh.parent.uuid, mesh.skeleton?.uuid ?? '', ...mesh.matrix.elements].join();
    groups.set(same, [...(groups.get(same) ?? []), mesh]);
  });
  // Never drawn with: every drawing of a shape has a material of its own
  const look = new THREE.ShaderMaterial({ side: THREE.DoubleSide });
  let made = 0;
  for (const parts of groups.values()) {
    const geometry = parts.length > 1 ? joined(THREE, parts.map(part => part.geometry)) : null;
    if (!geometry) continue;
    const [first] = parts as SkinnedMesh[];
    let shape: Mesh;
    if (first.isSkinnedMesh) {
      const bound = new THREE.SkinnedMesh(geometry, look);
      bound.bind(first.skeleton, first.bindMatrix);
      shape = bound;
    } else {
      shape = new THREE.Mesh(geometry, look);
    }
    shape.name = SHAPE;
    first.matrix.decompose(shape.position, shape.quaternion, shape.scale);
    // Drawn wherever its parts may be: they are told so too
    shape.frustumCulled = false;
    shape.layers.set(MOVER_LAYER);
    first.parent!.add(shape);
    for (const part of parts) {
      part.layers.disable(MOVER_LAYER);
      shapes.set(part, shape);
    }
    made++;
  }
  return made;
}
