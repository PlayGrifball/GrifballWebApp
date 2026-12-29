/**
 * The two cameras a Spartan wears, as the match's Blender file has them (spartans.py's helmet_cameras): in the visor, looking out over their own arms and
 * weapon, and behind the helmet. They hang from the head's bone, so they go where it goes: a run bobs, a swing swings them.
 */
import type { Camera, Matrix4, Object3D, SkinnedMesh, Vector3 } from 'three';

type Three = typeof import('three');
export type HelmetCamera = 'visor' | 'helmet';

/** Where they stand against the helmet, in meters: so far before its front, at this share of its height; so far behind and over it, looking down by so much. */
const BEFORE_VISOR = 0.015;
const EYES = 0.45;
const BEHIND = 0.42;
const OVER = 0.1;
const DOWN = 0.12;
/** A helmet about the head's bone where a model's own cannot be told (as the Blender file has it): from, to. */
const PLAIN = [[-0.15, 0, -0.12], [0.15, 0.3, 0.12]] as const;
/** How much of a corner has to hang on the head for it to be the helmet's. */
const HEADS = 0.9;

/** Where a model's cameras are, against its head's bone; null for a model without one. It is looked for once: every corner of the model is asked. */
export function helmetCameras(THREE: Three, model: Object3D): { head: Object3D, at: Record<HelmetCamera, Matrix4> } | null {
  const head = model.getObjectByName('b_head');
  if (!head) return null;
  // As the model was made it stands upright and looks along +x: there the helmet is measured
  const box = new THREE.Box3(), corner = new THREE.Vector3();
  let rest: Matrix4 | null = null;
  model.traverse(part => {
    const mesh = part as SkinnedMesh;
    const bone = mesh.isSkinnedMesh ? mesh.skeleton.bones.findIndex(one => one === head) : -1;
    const { position, skinIndex, skinWeight } = mesh.geometry?.attributes ?? {};
    if (bone < 0) return;
    rest ??= mesh.skeleton.boneInverses[bone].clone().invert();
    if (!position?.array || !skinIndex?.array || !skinWeight?.array) return;
    for (let i = 0; i < position.count; i++) {
      let share = 0;
      for (let k = 0; k < 4; k++) if (skinIndex.getComponent(i, k) === bone) share += skinWeight.getComponent(i, k);
      if (share >= HEADS) box.expandByPoint(corner.fromBufferAttribute(position, i).applyMatrix4(mesh.bindMatrix));
    }
  });
  const stands: Matrix4 = rest ?? head.matrixWorld.clone();
  if (box.isEmpty()) {
    const middle = new THREE.Vector3().setFromMatrixPosition(stands);
    box.set(new THREE.Vector3(...PLAIN[0]).add(middle), new THREE.Vector3(...PLAIN[1]).add(middle));
  }
  const { min, max } = box, back = stands.clone().invert(), up = new THREE.Vector3(0, 1, 0);
  const against = (place: Vector3, down: number) => {
    const looks = new THREE.Matrix4().lookAt(place, place.clone().add(new THREE.Vector3(1, -down, 0)), up).setPosition(place);
    return back.clone().multiply(looks);
  };
  return { head, at: {
    visor: against(new THREE.Vector3(max.x + BEFORE_VISOR, min.y + EYES * (max.y - min.y), 0), 0),
    helmet: against(new THREE.Vector3(min.x - BEHIND, max.y + OVER, 0), DOWN),
  } };
}

/** Puts a camera where one of them is now. */
export function wearCamera(THREE: Three, camera: Camera, { head, at }: NonNullable<ReturnType<typeof helmetCameras>>, which: HelmetCamera): void {
  head.updateWorldMatrix(true, false);
  // (the skeleton has a scale of its own, which a camera has not)
  new THREE.Matrix4().multiplyMatrices(head.matrixWorld, at[which]).decompose(camera.position, camera.quaternion, new THREE.Vector3());
}
