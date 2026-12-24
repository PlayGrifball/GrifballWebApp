/**
 * A player's own first-person arms for the theater's first-person camera, as the game's theater shows them: their render's
 * `fp-arms` model (their gloves, arms and shoulders in their coating, their Gravity Hammer and Energy Sword) posed by the
 * game's first-person clips, with the camera at the model's eye bone. The arms are drawn after the court, over it, with the
 * depth cleared and a camera of their own whose near plane is a centimeter away: nothing of the world right before the eye
 * (a wall, a teammate) ever cuts into them, and they are never clipped by the court's camera.
 */
import { reverseDepth } from './gameDepth';
import type { GLTF } from 'three/examples/jsm/loaders/GLTFLoader.js';
import { applyEnergySwords, BladeView, releaseModel, SceneRenderer } from '../../players';
import { FirstPersonClipFacts, FirstPersonLayer } from './replayFirstPerson';
import { showWeapon, weaponNodes } from './replayHeld';
import { HeldClass, WeaponClass } from './replayAnimation';

type Three = typeof import('three');
type Object3D = InstanceType<Three['Object3D']>;
type Group = InstanceType<Three['Group']>;
type Matrix4 = InstanceType<Three['Matrix4']>;
type Quaternion = InstanceType<Three['Quaternion']>;
type Vector3 = InstanceType<Three['Vector3']>;
type Camera = InstanceType<Three['PerspectiveCamera']>;
type AnimationClip = InstanceType<Three['AnimationClip']>;
type AnimationMixer = InstanceType<Three['AnimationMixer']>;
type AnimationAction = NonNullable<ReturnType<AnimationMixer['clipAction']>>;

/** The game's names for the eye (the camera's bone) and for the bone a weapon hangs from. */
export const eyeBone = 'b_camera_control';
export const weaponRootBone = 'b_c_root';
/** The clip every overlay is the difference from, and the poses an anchor is taken from, best first. */
const restClip = 'rest';
const anchorClips = ['hold', 'idle'];
/** How many players' arms are kept at once: each is a few megabytes of graphics memory. */
const armsKept = 4;
/** The arms' camera's near and far planes, in meters: the hands are a few centimeters to a meter from the eye. */
const armsNear = 0.01;
const armsFar = 20;

/** A weapon class's first-person clips: each by name, what its file says of it, and each overlay made a difference from the rest pose. */
interface FirstPersonSet { clips: Map<string, AnimationClip>, facts: Map<string, FirstPersonClipFacts>, additive: Map<string, AnimationClip> }

/** A player's arms, loaded. */
interface Arms {
  url: string,
  /** The model as loaded, in a holder the eye is placed by. */
  model: Group,
  holder: Group,
  mixer: AnimationMixer,
  eye: Object3D,
  weapons: Object3D[],
  /** The ball as it hangs from the weapon's root, when the ball's model has come; null until then (or without the bone). */
  ball: Object3D | null,
  weaponRoot: Object3D | undefined,
  /** The bones from the model down to the eye, each with its pose as loaded (before any clip moved it). */
  chain: { bone: Object3D, position: Vector3, quaternion: Quaternion, scale: Vector3 }[],
  /** Where the eye is in the model's own frame in each class's standing pose. */
  anchors: Map<FirstPersonSet, Matrix4>,
  actions: Map<AnimationClip, AnimationAction>,
  playing: Set<AnimationAction>,
}

/** What the first-person arms are asked: which player's, posed how, and where their eyes are. */
export interface FirstPersonPose {
  player: number,
  weapon: WeaponClass,
  layers: readonly FirstPersonLayer[],
  /** Whether the ball is in the hands. */
  ball: boolean,
  /** The eye in the scene (meters) and the way it looks (radians: `yaw` as a player faces, `pitch` up). */
  eye: readonly [number, number, number],
  yaw: number,
  pitch: number,
}

/** A player's first-person arms and the game's first-person clips, drawn over the scene through the player's eyes. */
export interface FirstPersonArms {
  /** Loads a player's arms (kept for when they are looked through again). False when they could not be read. */
  arms(player: number, url: string): Promise<boolean>;
  /** Whether a player's arms are loaded. */
  has(player: number): boolean;
  /** Takes a weapon class's first-person clips. False when the file could not be read or has none. */
  clips(weapon: WeaponClass, url: string): Promise<boolean>;
  /** What each clip of a class is, once its file has come; null until then. */
  facts(weapon: WeaponClass): ReadonlyMap<string, FirstPersonClipFacts> | null;
  /** The ball's model (sized in meters, centered on its origin) to hang from the hands of a carrier; null takes it away. */
  ballModel(model: Object3D | null): void;
  /**
   * Poses a player's arms and puts the camera at their eye: false (and nothing drawn) when their arms have not come.
   * The camera then follows the eye bone, the clips' own camera motion (a strike's shake, a landing's dip) with it.
   */
  pose(pose: FirstPersonPose, camera: Camera): boolean;
  /** Draws nothing until posed again. */
  hide(): void;
  /** Draws the arms over what the renderer drew, with the camera they were last posed for. Whether there were any. */
  draw(renderer: SceneRenderer, camera: Camera): boolean;
  /** The scene the arms are drawn in, to light like the court. */
  readonly scene: InstanceType<Three['Scene']>;
  dispose(): void;
}

/**
 * The rotation from the eye bone to a three.js camera: the camera looks along the bone's +X with the bone's +Z up (the
 * render service's contract), and a three.js camera looks along its own -Z with +Y up.
 */
export function eyeToCamera(THREE: Three): Quaternion {
  return new THREE.Quaternion().setFromRotationMatrix(new THREE.Matrix4().makeBasis(
    new THREE.Vector3(0, -1, 0), new THREE.Vector3(0, 0, 1), new THREE.Vector3(-1, 0, 0)));
}

/** A camera's turn for a player's aim: their front at `yaw` being the scene's (cos yaw, 0, -sin yaw), `pitch` up from level. */
export function aimQuaternion(THREE: Three, yaw: number, pitch: number): Quaternion {
  return new THREE.Quaternion().setFromEuler(new THREE.Euler(pitch, yaw - Math.PI / 2, 0, 'YXZ'));
}

export function createFirstPersonArms(
  THREE: Three,
  load: (url: string) => Promise<GLTF>,
  log: { warn(message: string, data?: Record<string, unknown>): void },
  blades?: () => BladeView,
  /** What is to be done with a player's arms before they can be shown (their shaders made): they are not drawn until it settles. */
  ready: (arms: Object3D) => Promise<void> = () => Promise.resolve(),
): FirstPersonArms {
  const scene = new THREE.Scene();
  scene.name = 'first-person';
  const armsCamera = new THREE.PerspectiveCamera(78, 1, armsNear, armsFar);
  const toCamera = eyeToCamera(THREE);
  const kept = new Map<number, Arms>();
  /** No clips at all: the arms stand at rest, anchored by their pose as loaded. */
  const noClips: FirstPersonSet = { clips: new Map(), facts: new Map(), additive: new Map() };
  const sets = new Map<WeaponClass, FirstPersonSet>();
  let ballSource: Object3D | null = null;
  let shown: Arms | null = null;
  let disposed = false;

  const forget = (arms: Arms) => {
    scene.remove(arms.holder);
    releaseModel(THREE, scene, arms.model);
  };

  /** The pose an anchor clip gives a bone: the clip's first key for each of its moves the clip has, else the bone's pose as loaded. */
  const anchorOf = (arms: Arms, set: FirstPersonSet): Matrix4 => {
    const had = arms.anchors.get(set);
    if (had) return had;
    const clip = anchorClips.map(name => set.clips.get(name)).find(found => found !== undefined);
    // A bone's first key of a move the clip has, else its pose as loaded
    const keyOf = <T extends Vector3 | Quaternion>(bone: Object3D, property: string, loaded: T): T => {
      const values = clip?.tracks.find(track => track.name === `${bone.name}.${property}`)?.values;
      return values ? loaded.clone().fromArray(Array.from(values)) as T : loaded;
    };
    const anchor = new THREE.Matrix4();
    const local = new THREE.Matrix4();
    for (const { bone, position, quaternion, scale } of arms.chain) {
      local.compose(keyOf(bone, 'position', position), keyOf(bone, 'quaternion', quaternion), keyOf(bone, 'scale', scale));
      anchor.multiply(local);
    }
    arms.anchors.set(set, anchor);
    return anchor;
  };

  /** Plays the layers on a player's arms: the actions they ask for, at their places and weights, and no other. */
  const play = (arms: Arms, set: FirstPersonSet | null, layers: readonly FirstPersonLayer[]) => {
    const now = new Set<AnimationAction>();
    for (const layer of set ? layers : []) {
      const clip = layer.additive ? set!.additive.get(layer.clip) : set!.clips.get(layer.clip);
      if (!clip) continue;
      let action = arms.actions.get(clip);
      if (!action) {
        action = arms.mixer.clipAction(clip, undefined, layer.additive ? THREE.AdditiveAnimationBlendMode : THREE.NormalAnimationBlendMode);
        arms.actions.set(clip, action);
      }
      action.play();
      action.time = layer.time;
      action.setEffectiveWeight(layer.weight);
      now.add(action);
    }
    for (const action of arms.playing) if (!now.has(action)) action.stop();
    arms.playing = now;
    arms.mixer.update(0);
  };

  /** Hangs the ball's model from a player's weapon root, at its own size whatever the bone's scale. */
  const hangBall = (arms: Arms) => {
    if (arms.ball) {
      arms.ball.removeFromParent();
      arms.ball = null;
    }
    if (!ballSource || !arms.weaponRoot) return;
    const ball = new THREE.Group();
    ball.name = 'first-person-ball';
    ball.add(ballSource.clone(true));
    arms.model.updateMatrixWorld(true);
    const scale = arms.weaponRoot.getWorldScale(new THREE.Vector3());
    ball.scale.set(1 / scale.x, 1 / scale.y, 1 / scale.z);
    ball.visible = false;
    arms.weaponRoot.add(ball);
    arms.ball = ball;
  };

  const place = new THREE.Vector3();
  const turn = new THREE.Quaternion();
  const anchorAt = { position: new THREE.Vector3(), quaternion: new THREE.Quaternion(), scale: new THREE.Vector3() };

  const api: FirstPersonArms = {
    scene,
    async arms(player, url) {
      const had = kept.get(player);
      if (had?.url === url) return true;
      try {
        const gltf = await load(url);
        const model = gltf.scene;
        const eye = model.getObjectByName(eyeBone);
        if (!eye) {
          releaseModel(THREE, scene, model);
          log.warn('A player\'s first-person arms have no eye', { url });
          return false;
        }
        // Read before the blades are given their shader: a weapon is known by its mark
        const weapons = weaponNodes(model);
        await applyEnergySwords(THREE, model, i => gltf.parser.getDependency('texture', i), log, blades);
        if (disposed) {
          releaseModel(THREE, scene, model);
          return false;
        }
        // The eye is inside them: what the arms are bounded by at rest says nothing of where they are seen
        model.traverse(part => { part.frustumCulled = false; });
        const chain: Arms['chain'] = [];
        for (let bone: Object3D | null = eye; bone && bone !== model; bone = bone.parent)
          chain.unshift({ bone, position: bone.position.clone(), quaternion: bone.quaternion.clone(), scale: bone.scale.clone() });
        const holder = new THREE.Group();
        holder.name = `arms-${player}`;
        holder.add(model);
        holder.visible = false;
        const arms: Arms = {
          url, model, holder, eye, weapons, chain, ball: null, weaponRoot: model.getObjectByName(weaponRootBone),
          mixer: new THREE.AnimationMixer(model), anchors: new Map(), actions: new Map(), playing: new Set(),
        };
        showWeapon(weapons, 'none');
        hangBall(arms);
        await ready(holder);
        if (disposed) {
          releaseModel(THREE, scene, model);
          return false;
        }
        // Others of theirs may have come meanwhile
        const older = kept.get(player);
        if (older) forget(older);
        scene.add(holder);
        kept.delete(player);
        kept.set(player, arms);
        // The players looked through longest ago go first
        for (const [other, old] of kept) {
          if (kept.size <= armsKept) break;
          if (old === shown) continue;
          forget(old);
          kept.delete(other);
        }
        return true;
      } catch (error) {
        log.warn('A player\'s first-person arms could not be read', { url, error: String(error) });
        return false;
      }
    },
    has: player => kept.has(player),
    async clips(weapon, url) {
      try {
        const gltf = await load(url);
        if (disposed) return false;
        const clips = new Map<string, AnimationClip>();
        const facts = new Map<string, FirstPersonClipFacts>();
        // What the file says of each clip is beside it (its extras), in the clips' own order
        const described = (gltf.parser.json as { animations?: { extras?: Record<string, unknown> }[] }).animations ?? [];
        gltf.animations.forEach((clip, index) => {
          const extras = described[index].extras ?? {};
          const layer = extras['layer'] === 'overlay' || extras['layer'] === 'rest' ? extras['layer'] : 'base';
          clips.set(clip.name, clip);
          facts.set(clip.name, { duration: typeof extras['duration'] === 'number' ? extras['duration'] : clip.duration, layer });
        });
        const rest = clips.get(restClip);
        const additive = new Map<string, AnimationClip>();
        for (const [name, fact] of facts) {
          if (fact.layer !== 'overlay') continue;
          // An overlay is what it moves away from the rest pose: without the rest pose it cannot be added, and is left out
          if (!rest) {
            facts.delete(name);
            continue;
          }
          const clip = clips.get(name)!.clone();
          // A move the rest pose does not have would be added whole: none is
          clip.tracks = clip.tracks.filter(track => rest.tracks.some(had => had.name === track.name));
          additive.set(name, THREE.AnimationUtils.makeClipAdditive(clip, 0, rest));
        }
        if (clips.size === 0) return false;
        sets.set(weapon, { clips, facts, additive });
        return true;
      } catch (error) {
        log.warn('The first-person clips could not be read', { url, error: String(error) });
        return false;
      }
    },
    facts: weapon => sets.get(weapon)?.facts ?? null,
    ballModel(model) {
      ballSource = model;
      for (const arms of kept.values()) hangBall(arms);
    },
    pose(pose, camera) {
      const arms = kept.get(pose.player);
      if (shown && shown !== arms) shown.holder.visible = false;
      shown = arms ?? null;
      if (!arms) return false;
      // The class's own clips, else (until they come) another's standing pose: the hands are never empty for long
      const own = sets.get(pose.weapon);
      const set = own ?? sets.get('hammer') ?? sets.get('sword') ?? sets.get('ball') ?? null;
      const standing = anchorClips.filter(clip => set?.clips.has(clip)).slice(0, 1).map(clip => ({ clip, weight: 1, time: 0, additive: false }));
      play(arms, set, own ? pose.layers : standing);
      const held: HeldClass = pose.weapon === 'ball' ? 'none' : pose.weapon;
      showWeapon(arms.weapons, held);
      if (arms.ball) arms.ball.visible = pose.ball;
      // The model placed so that its eye, standing, is the player's: at their eyes, turned the way they look
      const anchor = anchorOf(arms, set ?? noClips);
      anchor.decompose(anchorAt.position, anchorAt.quaternion, anchorAt.scale);
      turn.copy(aimQuaternion(THREE, pose.yaw, pose.pitch)).multiply(toCamera.clone().invert()).multiply(anchorAt.quaternion.invert());
      arms.holder.quaternion.copy(turn);
      arms.holder.position.set(...pose.eye).sub(place.copy(anchorAt.position).applyQuaternion(turn));
      arms.holder.visible = true;
      arms.holder.updateMatrixWorld(true);
      // The camera is the eye bone, as it moves in the clips
      arms.eye.getWorldPosition(camera.position);
      arms.eye.getWorldQuaternion(camera.quaternion).multiply(toCamera);
      camera.updateMatrixWorld(true);
      return true;
    },
    hide() {
      if (shown) shown.holder.visible = false;
      shown = null;
    },
    draw(renderer, camera) {
      if (!shown) return false;
      armsCamera.fov = camera.fov;
      armsCamera.aspect = camera.aspect;
      reverseDepth(armsCamera, camera.reversedDepth);
      armsCamera.updateProjectionMatrix();
      // As far aside as the court is drawn, for the antialiasing (gameTemporal.ts)
      for (const i of [8, 9]) armsCamera.projectionMatrix.elements[i] = camera.projectionMatrix.elements[i];
      armsCamera.projectionMatrixInverse.copy(armsCamera.projectionMatrix).invert();
      armsCamera.position.copy(camera.position);
      armsCamera.quaternion.copy(camera.quaternion);
      armsCamera.updateMatrixWorld(true);
      // Over the court, whatever of it is nearer: its depth cleared, its colors kept
      const clearing = renderer.autoClear;
      renderer.autoClear = false;
      renderer.clearDepth();
      renderer.render(scene, armsCamera);
      renderer.autoClear = clearing;
      return true;
    },
    dispose() {
      disposed = true;
      for (const arms of kept.values()) forget(arms);
      kept.clear();
      shown = null;
    },
  };
  return api;
}
