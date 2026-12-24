/**
 * A see-through piece seen from both sides, drawn as two pieces: its back, then its front. three.js draws one so too, in
 * one go, by turning its material round twice a frame; each turn has it work the material's shader out again (on Sigma
 * Stadium's 13 such pieces a tenth of the page's time). Two pieces with a side each are the same draws in the same order.
 */
type Three = typeof import('three');
type Object3D = InstanceType<Three['Object3D']>;
type Mesh = InstanceType<Three['Mesh']>;
type Material = InstanceType<Three['Material']>;

/** Whether three.js draws a material in two goes, and a copy of it would be the same (what is joined to a shader is not copied). */
const inTwo = (THREE: Three, material: Material) =>
  material.transparent && material.side === THREE.DoubleSide && !material.forceSinglePass && !Object.hasOwn(material, 'onBeforeCompile');

/**
 * Parts every such piece under `root` in its two sides, sharing its geometry; the front follows its back in the scene
 * and in drawing (three.js draws two pieces as far off in the order they were made). To be called before anything is
 * joined to the materials' shaders: a side is a material of its own. How many pieces were parted.
 */
export function partSides(THREE: Three, root: Object3D): number {
  const pieces: Mesh[] = [];
  root.traverse(part => {
    const mesh = part as Mesh & { isInstancedMesh?: boolean, isSkinnedMesh?: boolean };
    if (mesh.isMesh && !mesh.isInstancedMesh && !mesh.isSkinnedMesh && mesh.children.length === 0 && !Array.isArray(mesh.material) && inTwo(THREE, mesh.material)) pieces.push(mesh);
  });
  const sides = new Map<Material, { back: Material, front: Material }>();
  for (const piece of pieces) {
    const whole = piece.material as Material;
    let own = sides.get(whole);
    if (!own) {
      own = { back: whole.clone(), front: whole.clone() };
      own.back.side = THREE.BackSide;
      own.front.side = THREE.FrontSide;
      sides.set(whole, own);
    }
    const front = piece.clone();
    front.material = own.front;
    piece.material = own.back;
    piece.parent?.add(front);
  }
  // Still worn by a piece this leaves whole (an instanced one), a material is not let go of
  const worn = new Set<Material>();
  root.traverse(part => { for (const material of [(part as Mesh).material ?? []].flat()) worn.add(material); });
  for (const whole of sides.keys()) if (!worn.has(whole)) whole.dispose();
  return pieces.length;
}
