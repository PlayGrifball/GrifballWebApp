/**
 * A see-through piece seen from both sides, drawn as two pieces: its back, then its front. three.js draws one so too, in
 * one go, by turning its material round twice a frame; each turn has it work the material's shader out again (on Sigma
 * Stadium's 13 such pieces a tenth of the page's time). Two pieces with a side each are the same draws in the same order.
 */
import { canCopy, copyJoined } from './shaderPatch';

type Three = typeof import('three');
type Object3D = InstanceType<Three['Object3D']>;
type Mesh = InstanceType<Three['Mesh']>;
type Material = InstanceType<Three['Material']>;

/**
 * Gives the pieces under `root` that bones move materials of their own where they share one with pieces that none do (a
 * Spartan's armor with its weapons): three.js works a shared material's shader out again at each turn from one to the
 * other, every frame. To be called before anything is joined to the materials' shaders. How many materials were copied.
 */
export function partSkinned(root: Object3D): number {
  const users = [new Map<Material, Mesh[]>(), new Map<Material, Mesh[]>()];
  root.traverse(part => {
    const mesh = part as Mesh & { isSkinnedMesh?: boolean };
    if (!mesh.isMesh || Array.isArray(mesh.material)) return;
    const of = users[Number(!!mesh.isSkinnedMesh)];
    of.set(mesh.material, [...(of.get(mesh.material) ?? []), mesh]);
  });
  let copied = 0;
  for (const [material, still] of users[0]) {
    if (!users[1].has(material) || Object.hasOwn(material, 'onBeforeCompile')) continue;
    const own = material.clone();
    for (const mesh of still) mesh.material = own;
    copied++;
  }
  return copied;
}

/** Whether three.js draws a material in two goes, and a copy of it would be the same. */
const inTwo = (THREE: Three, material: Material) =>
  material.transparent && material.side === THREE.DoubleSide && !material.forceSinglePass && canCopy(material);

/**
 * Parts every such piece under `root` in its two sides, sharing its geometry; the front follows its back in the scene
 * and in drawing (three.js draws two pieces as far off in the order they were made). A set drawn in one go is parted in two sets. A side is a material of its own, with
 * all that was joined to the whole's shader. How many pieces were parted.
 */
export function partSides(THREE: Three, root: Object3D): number {
  const pieces: Mesh[] = [];
  root.traverse(part => {
    const mesh = part as Mesh & { isSkinnedMesh?: boolean };
    if (mesh.isMesh && !mesh.isSkinnedMesh && mesh.children.length === 0 && !Array.isArray(mesh.material) && inTwo(THREE, mesh.material)) pieces.push(mesh);
  });
  const sides = new Map<Material, { back: Material, front: Material }>();
  for (const piece of pieces) {
    const whole = piece.material as Material;
    let own = sides.get(whole);
    if (!own) {
      own = { back: whole.clone(), front: whole.clone() };
      own.back.side = THREE.BackSide;
      own.front.side = THREE.FrontSide;
      for (const side of [own.back, own.front]) copyJoined(whole, side);
      sides.set(whole, own);
    }
    const front = piece.clone();
    front.material = own.front;
    piece.material = own.back;
    piece.parent?.add(front);
  }
  // Still worn by a piece this leaves whole (one with something on it), a material is not let go of
  const worn = new Set<Material>();
  root.traverse(part => { for (const material of [(part as Mesh).material ?? []].flat()) worn.add(material); });
  for (const whole of sides.keys()) if (!worn.has(whole)) whole.dispose();
  return pieces.length;
}
