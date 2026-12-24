/**
 * The weapon a Spartan has not in the hands, carried on the body as the game does.
 *
 * EXACT (the game's tags: the Spartans' body 52681, the Energy Sword 44604, the Gravity Hammer 32486): the sword is stowed at the
 * body's marker `weapon_thigh`, on the bone of the right thigh, the hammer at `weapon_back`, on the torso's; there the weapon's
 * own marker `weapon_stow_anchor` lies on the body's. The bones stand in the model's files as they do in the tag. A stowed sword
 * is its handle: its blade is off.
 * The dead have none on them, as in the game (the owner's word); the replay's file does not say where theirs fell.
 * INFERRED: who has both. The replay's file says what is in the hands, not what else a player has: in Grifball everybody has the
 * hammer and the sword, elsewhere nothing is shown. The ball's carrier has both on the body.
 *
 * Only a light model has it, whose weapons are marked (weaponNodes): the copies share what the held one is drawn with.
 */
import { HeldClass } from './replayAnimation';

type Three = typeof import('three');
type Object3D = InstanceType<Three['Object3D']>;
type Mesh = InstanceType<Three['Mesh']>;
type Material = InstanceType<Three['Material']>;
type Matrix4 = InstanceType<Three['Matrix4']>;
/** A marker: its place, and its turn (x, y, z, w), on its bone. */
type Marker = readonly [readonly [number, number, number], readonly [number, number, number, number]];

/** Exact: the weapons by the catalog's names, the bone each is stowed on, the body's marker and the weapon's own. */
export const STOWED: Readonly<Record<string, { held: HeldClass, bone: string, body: Marker, anchor: Marker }>> = {
  'Energy Sword': {
    held: 'sword', bone: 'b_r_thigh',
    body: [[0.04379, 0.04691, -0.00195], [0.00272, 0.00464, 0.7266, 0.68704]], anchor: [[-0.00116, 0.01086, -0.00186], [0, 0, 0, 1]],
  },
  'Gravity Hammer': {
    held: 'hammer', bone: 'b_torso',
    body: [[-0.08218, -0.01305, 0.02919], [0.66745, 0.69752, -0.1728, 0.19522]], anchor: [[0.00005, -0.00276, 0.09506], [-0.44532, 0.10113, -0.88932, 0.02387]],
  },
};

/** The weapons on a Spartan's body. */
export interface StowedWeapons {
  /** Shows those that are not `held`; none for a player who has no second weapon. */
  show(held: HeldClass, armed: boolean): void;
  /** Has them on a player who is alive, and none on a body. */
  wear(alive: boolean): void;
}

/** Whether a mesh is a blade (or another thing of light): seen through, or drawn by a shader of its own. */
const isLight = (material: Material): boolean => material.transparent || !!(material as { isShaderMaterial?: boolean }).isShaderMaterial;

/**
 * Hangs a copy of each of the model's marked `weapons` where the game stows it, hidden. After the model's parts are
 * joined, so that there are few, and before its outline and shadows are made, which it then has too.
 */
export function stowWeapons(THREE: Three, model: Object3D, weapons: readonly Object3D[]): StowedWeapons {
  const matrixOf = ([place, turn]: Marker): Matrix4 =>
    new THREE.Matrix4().compose(new THREE.Vector3(...place), new THREE.Quaternion(...turn).normalize(), new THREE.Vector3(1, 1, 1));
  // From a file's axes (y up) to the game's (z up)
  const upright = new THREE.Matrix4().makeRotationX(Math.PI / 2);
  const made: { node: Object3D, held: HeldClass }[] = [];
  for (const weapon of weapons) {
    const stowed = STOWED[weapon.userData['weapon'] as string], bone = stowed && model.getObjectByName(stowed.bone);
    if (!bone) continue;
    const node = new THREE.Group();
    node.name = `stowed:${stowed.held}`;
    // Marked as a weapon part, which moves by itself (joinShapes), but none that the hands could hold (weaponNodes)
    node.userData = { weapon: '', stowed: stowed.held };
    node.applyMatrix4(matrixOf(stowed.body).multiply(matrixOf(stowed.anchor).invert()).multiply(upright));
    weapon.traverse(part => {
      const mesh = part as Mesh;
      if (!mesh.isMesh || [mesh.material].flat().some(isLight)) return;
      const copy = new THREE.Mesh(mesh.geometry, mesh.material);
      copy.name = mesh.name;
      // Where it is in the weapon, whose own node rests at scale 0
      for (let at: Object3D | null = mesh; at && at !== weapon; at = at.parent) {
        at.updateMatrix();
        copy.matrix.premultiply(at.matrix);
      }
      copy.matrix.decompose(copy.position, copy.quaternion, copy.scale);
      node.add(copy);
    });
    node.visible = false;
    bone.add(node);
    made.push({ node, held: stowed.held });
  }
  let hands: HeldClass | null = null, worn = true;
  const see = () => { for (const each of made) each.node.visible = worn && hands !== null && each.held !== hands; };
  return {
    show(held, armed) {
      hands = armed ? held : null;
      see();
    },
    wear(alive) {
      if (worn === alive) return;
      worn = alive;
      see();
    },
  };
}
