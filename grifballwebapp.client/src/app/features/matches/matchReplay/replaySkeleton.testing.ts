import * as THREE from 'three';

/**
 * A Spartan's skeleton for the specs, standing with its arms hung and its knees a little bent: the bones that movement
 * and falls use, by the game's names, at round lengths (a unit is 3.048 m, z up under the pedestal, as in the models).
 */
export function skeleton(): THREE.Group {
  const model = new THREE.Group();
  const bone = (name: string, parent: THREE.Object3D, ahead: number, left: number, up: number) => {
    const made = new THREE.Bone();
    made.name = name;
    made.position.set(ahead, left, up);
    parent.add(made);
    return made;
  };
  const armature = bone('spartan_armor_Armature', model, 0, 0, 0);
  armature.scale.setScalar(3.048);
  const pedestal = bone('b_pedestal', armature, 0, 0, 0);
  pedestal.rotation.x = -Math.PI / 2;
  const pelvis = bone('b_pelvis', pedestal, 0, 0, 0.4);
  const low = bone('b_spine1', pelvis, 0, 0, 0.03);
  const middle = bone('b_spine2', low, 0, 0, 0.04);
  const high = bone('b_spine3', middle, 0, 0, 0.04);
  const neck = bone('b_neck0', high, 0, 0, 0.08);
  bone('b_head', bone('b_neck1', neck, 0, 0, 0.02), 0, 0, 0.02);
  for (const [side, sign] of [['l', 1], ['r', -1]] as const) {
    const clavicle = bone(`b_${side}_clav`, high, 0, 0.01 * sign, 0.05);
    const shoulder = bone(`b_${side}_upperarm`, clavicle, 0, 0.055 * sign, 0);
    const elbow = bone(`b_${side}_forearm`, shoulder, -0.01, 0, -0.1);
    const hand = bone(`b_${side}_hand`, elbow, 0.02, 0, -0.09);
    bone(`b_${side}_middle3`, hand, 0, 0, -0.06);
    if (side === 'r') bone('b_r_grip', hand, 0, 0, -0.03);
    const hip = bone(`b_${side}_thigh`, pelvis, 0, 0.045 * sign, 0);
    const knee = bone(`b_${side}_calf`, hip, 0.03, 0, -0.165);
    const ankle = bone(`b_${side}_foot`, knee, -0.03, 0, -0.18);
    bone(`b_${side}_toe`, ankle, 0.047, 0, -0.038);
  }
  return model;
}

/** Where a bone of a model is in the scene. */
export function placeOf(model: THREE.Object3D, name: string): THREE.Vector3 {
  return model.getObjectByName(name)!.getWorldPosition(new THREE.Vector3());
}

/** That skeleton as a model's file: `triangle` (a glTF data address with one mesh) is drawn at its root. */
export function skeletonModel(triangle: string): string {
  const gltf = JSON.parse(atob(triangle.split(',')[1]));
  const nodes: object[] = [];
  const add = (part: THREE.Object3D): number => {
    const index = nodes.push({}) - 1;
    nodes[index] = {
      name: part.name, translation: part.position.toArray(), rotation: part.quaternion.toArray(), scale: part.scale.toArray(),
      ...(part.children.length > 0 ? { children: part.children.map(child => add(child)) } : { mesh: 0 }),
    };
    return index;
  };
  gltf.scenes[0].nodes = [add(skeleton().children[0])];
  gltf.nodes = nodes;
  return 'data:model/gltf+json;base64,' + btoa(JSON.stringify(gltf));
}
