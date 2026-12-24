/**
 * What a Spartan holds in a replay. A Spartan's model carries the weapons its owner picked (a skewer, a sniper rifle,
 * the hammer, the sword...), each hidden (scaled to nothing) until one of the model's own clips shows it in the hands;
 * the light model has only one, shown by its stance and, as the file has it, at full size. Grifball has two weapons, the
 * hammer and the sword: the scene shows the one the film says, and no other, whatever else the model carries.
 */
import { ENERGY_SWORD_EXTENSION } from '../../players';
import { HeldClass } from './replayAnimation';

type Three = typeof import('three');
type Object3D = InstanceType<Three['Object3D']>;
type Material = InstanceType<Three['Material']>;
type AnimationClip = InstanceType<Three['AnimationClip']>;
type KeyframeTrack = AnimationClip['tracks'][number];

/** The tracks of a clip that move something other than the Spartan's own bones: the weapons. */
function weaponTracks(clip: AnimationClip): KeyframeTrack[] {
  return clip.tracks.filter(track => !track.name.startsWith('b_') && !track.name.startsWith('spartan_armor'));
}

/** Whether a part of a model is, or has in it, an energy sword's blade. */
function hasBlade(part: Object3D): boolean {
  let blade = false;
  part.traverse(o => {
    // A loaded model's mesh has one material (a mesh of several comes as a group of meshes)
    const material = (o as { material?: Material }).material;
    if (material?.userData['gltfExtensions']?.[ENERGY_SWORD_EXTENSION] !== undefined) blade = true;
  });
  return blade;
}

/**
 * The game's tag for the Gravity Hammer, which a full model's nodes are named by (the light model keeps the weapon's
 * own name): read from the real models, where only the hammer's nodes carry it.
 */
const hammerTag = '-1920253304';

/** The name of the node a track moves. */
function nodeOf(THREE: Three, track: KeyframeTrack): string {
  return THREE.PropertyBinding.parseTrackName(track.name).nodeName;
}

/** Whether a node is the Gravity Hammer: by its name in the light model, or by the game's tag in a full one. */
function isHammer(name: string): boolean {
  return /hammer/i.test(name) || name.startsWith(hammerTag);
}

/**
 * The weapon a clip shows in the hands: the sword when a part it shows has a blade, the hammer when all it shows is the
 * hammer, null for none or for any other weapon (a model's owner may hold a skewer in their stance: never shown).
 */
function shownBy(THREE: Three, model: Object3D, clip: AnimationClip): HeldClass | null {
  let shown: HeldClass | null = null;
  for (const track of weaponTracks(clip)) {
    const { nodeName, propertyName } = THREE.PropertyBinding.parseTrackName(track.name);
    if (propertyName !== 'scale' || track.values.every(value => value === 0)) continue;
    // A clip of the model's own names only the model's own parts
    if (hasBlade(THREE.PropertyBinding.findNode(model, nodeName) as Object3D)) return 'sword';
    if (!isHammer(nodeName)) return null;
    shown = 'hammer';
  }
  return shown;
}

/**
 * For each thing the hands can hold, a clip of every weapon part of the model that shows that weapon and scales all the
 * others to nothing: made once a model, from the first of the model's clips that shows that weapon. A model with no clip
 * that shows it (the light model has only its stance, which shows what its owner picked) gets a clip that hides every
 * part, so the hands are empty rather than holding another weapon. `none` (the ball, or hands the film says are empty)
 * hides every part too: a part no clip touches would otherwise stay as the model has it, which for the light model is
 * full size. Null only for a model with no weapon parts at all.
 */
export function heldClips(THREE: Three, model: Object3D, clips: readonly AnimationClip[]): Record<HeldClass, AnimationClip | null> {
  const shown = clips.map(clip => shownBy(THREE, model, clip));
  const parts = new Set(clips.flatMap(clip => weaponTracks(clip)).map(track => nodeOf(THREE, track)));
  const held = (weapon: HeldClass): AnimationClip | null => {
    const source = weapon === 'none' ? undefined : clips[shown.indexOf(weapon)];
    const tracks = source ? weaponTracks(source) : [];
    const covered = new Set(tracks.map(track => nodeOf(THREE, track)));
    for (const part of parts)
      if (!covered.has(part)) tracks.push(new THREE.VectorKeyframeTrack(`${part}.scale`, [0], [0, 0, 0]));
    return tracks.length > 0 ? new THREE.AnimationClip(`held ${weapon}`, -1, tracks) : null;
  };
  return { hammer: held('hammer'), sword: held('sword'), none: held('none') };
}

/** A clip without its weapon tracks: the stance a model stands in until the game's clips come moves only its body, the held clips its hands. */
export function bodyOnly(THREE: Three, clip: AnimationClip): AnimationClip {
  const weapons = new Set(weaponTracks(clip));
  return new THREE.AnimationClip(clip.name, clip.duration, clip.tracks.filter(track => !weapons.has(track)));
}

/** The catalog's names of Grifball's two weapons, as the light model's weapon nodes carry them (`userData.weapon`). */
const weaponNames: Record<HeldClass, string | null> = { hammer: 'Gravity Hammer', sword: 'Energy Sword', none: null };

/**
 * The weapons a light model carries, each one node under the grip bone that the render service marks with
 * `extras: { weapon: "<catalog name>" }` (three.js: `userData.weapon`). Found only by that mark, never by node name (a
 * loader rewrites names). Empty for a model that has none: an older render, whose weapons are told apart by the heuristics above.
 */
export function weaponNodes(model: Object3D): Object3D[] {
  const nodes: Object3D[] = [];
  model.traverse(o => {
    // One stowed on the body is no weapon of the hands (replayStowed.ts)
    if (typeof o.userData['weapon'] === 'string' && o.userData['stowed'] === undefined) nodes.push(o);
  });
  return nodes;
}

/**
 * Shows what the film says is in the hands among a model's weapon nodes: the hammer or the sword when the model carries it,
 * nothing else; every other weapon (the stance's too, which the model's stance clip would show) is hidden, and so is
 * every one for the ball's carrier and for empty hands.
 */
export function showWeapon(nodes: readonly Object3D[], held: HeldClass): void {
  for (const node of nodes) {
    const shown = node.userData['weapon'] === weaponNames[held];
    node.visible = shown;
    // A node rests at scale 0 until shown
    if (shown) node.scale.set(1, 1, 1);
  }
}
