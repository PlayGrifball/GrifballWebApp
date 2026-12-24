/**
 * The Thruster, the armor ability on a Spartan's lower back.
 *
 * Grifball is played in versions: with a Thruster for everybody, with no ability at all, and long ago with abilities to
 * pick up. The replay does not say which, nor who carries what; it has every use of a Thruster. MEASURED on 335 replays: with
 * a Thruster for everybody 79 to 95% of the lives have a use, else none (two uses at most in a whole match, misread), and
 * nothing in between. So at least half of the lives with one says everybody has it; anything less says nothing, and none is
 * shown: also where they are picked up, whose moment the replay does not have.
 *
 * EXACT (the game's tags: the Spartans' body 52681, the Thruster's model 1896936491): it hangs on the pelvis, at the body's
 * marker `equipment`. INFERRED: with its own middle there. It comes off at a death by its name (replayDying.ts).
 */
import type { Replay } from './replayFile';

type Three = typeof import('three');
type Object3D = InstanceType<Three['Object3D']>;
type Mesh = InstanceType<Three['Mesh']>;

/** A life shorter than this, in seconds, may well end without a use. */
export const SHORT_LIFE = 5;
/** The share of the longer lives with a use from which on everybody has a Thruster. */
export const EVERYBODY = 0.5;
export const THRUSTER = 'thruster';
const PELVIS = 'b_pelvis', PLACE = [-0.0529, 0.0301, 0.0009] as const, TURN = [-0.59437, -0.38304, 0.38304, 0.59437] as const;

/** Whether everybody in this match has a Thruster. */
export function hasThrusters({ grifball, players, thrusts, tickRate }: Pick<Replay, 'grifball' | 'players' | 'thrusts' | 'tickRate'>): boolean {
  if (!grifball) return false;
  const lives = players.flatMap(player => player.lives).map(({ player, t, death }) => ({ player, from: t[0], to: death ?? t[t.length - 1] }))
    .filter(({ from, to }) => to - from >= SHORT_LIFE * tickRate);
  const used = lives.filter(({ player, from, to }) => thrusts.some(thrust => thrust.player === player && thrust.tick >= from && thrust.tick <= to));
  return lives.length > 0 && used.length >= EVERYBODY * lives.length;
}

/** The mesh of a Thruster's file, which every Spartan's shares; null when the file has none. */
export const thrusterIn = (file: Object3D): Mesh | null => {
  let found: Mesh | null = null;
  file.getObjectByName(THRUSTER)?.traverse(part => { if ((part as Mesh).isMesh) found ??= part as Mesh; });
  return found;
};

/** Hangs a Thruster on a Spartan's model, before its outline and shadows are made, which it then has too. */
export function wearThruster(THREE: Three, model: Object3D, thruster: Mesh | null): void {
  const pelvis = model.getObjectByName(PELVIS);
  if (!thruster || !pelvis) return;
  const node = new THREE.Group(), mesh = new THREE.Mesh(thruster.geometry, thruster.material);
  node.name = THRUSTER;
  // Marked as a part that moves by itself (joinShapes), but none that the hands could hold (weaponNodes)
  node.userData = { weapon: '', stowed: THRUSTER };
  mesh.name = 'thruster-model';
  node.add(mesh);
  // The marker's place and turn, then from the file's axes (y up) to the game's (z up)
  node.applyMatrix4(new THREE.Matrix4().compose(new THREE.Vector3(...PLACE), new THREE.Quaternion(...TURN).normalize(), new THREE.Vector3(1, 1, 1))
    .multiply(new THREE.Matrix4().makeRotationX(Math.PI / 2)));
  pelvis.add(node);
}
