/**
 * What a Spartan holds in a replay. A Spartan's model carries every weapon it can hold, each hidden (scaled to nothing)
 * until one of the model's own clips shows it in the hands. Which clip shows which weapon is read from the clips
 * themselves, not from their names: a model made with other poses still has its hammer in its hands.
 */
import { ENERGY_SWORD_EXTENSION } from '../../players';
import { WeaponClass } from './replayAnimation';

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

/** The weapon a clip shows in the hands: the sword when a part it shows has a blade, the hammer for anything else, null for none. */
function shownBy(THREE: Three, model: Object3D, clip: AnimationClip): WeaponClass | null {
  let shown: WeaponClass | null = null;
  for (const track of weaponTracks(clip)) {
    const { nodeName, propertyName } = THREE.PropertyBinding.parseTrackName(track.name);
    if (propertyName !== 'scale' || track.values.every(value => value === 0)) continue;
    // A clip of the model's own names only the model's own parts
    if (hasBlade(THREE.PropertyBinding.findNode(model, nodeName) as Object3D)) return 'sword';
    shown = 'hammer';
  }
  return shown;
}

/**
 * For each weapon class, a clip of only the weapons' parts that shows its weapon and hides the others: made once a
 * model, from the first of the model's clips that shows that weapon, or from its stance when none does (so the hands
 * are not left empty). The ball's class holds no weapon (the scene draws the ball).
 */
export function heldClips(THREE: Three, model: Object3D, clips: readonly AnimationClip[], stance: AnimationClip | null): Record<WeaponClass, AnimationClip | null> {
  const shown = clips.map(clip => shownBy(THREE, model, clip));
  const held = (weapon: WeaponClass): AnimationClip | null => {
    const tracks = weaponTracks(clips[shown.indexOf(weapon)] ?? stance ?? new THREE.AnimationClip('none', -1, []));
    return tracks.length > 0 ? new THREE.AnimationClip(`held ${weapon}`, -1, tracks) : null;
  };
  return { hammer: held('hammer'), sword: held('sword'), ball: null };
}
