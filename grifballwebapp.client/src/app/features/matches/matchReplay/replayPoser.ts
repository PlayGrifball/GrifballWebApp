/**
 * A Spartan's whole pose at a moment, by the game's rules: the clips of the one thing they do, what is left of the thing
 * before (which dies away over a fifth of a second), what a swing or a throw takes over, how they lean as they speed up,
 * and the pose for the way they aim against the way their hips face. All of it numbers (replayPoses.ts), told by the
 * replay alone, so it is the same at a moment whatever was shown before.
 */
import type { AnimationClip, Object3D } from 'three';
import { ClipLayer, WeaponClass } from './replayAnimation';
import { ReplayLife } from './replayFile';
import { BodyPlan, Posing } from './replayMover';
import { addAim, addExtras, addLag, AimGrid, aimGrid, Extras, extrasOf, Lag, lagOf, mixPose, Pose, PoseBones, poseBones, PoseClip, poseClip, poseOf, sampleClip } from './replayPoses';

/** Seconds in which what is left of the pose before a change dies away: the game's own for a Spartan. */
const lagSeconds = 0.2;
/** How long before a change the pose is looked at to tell how fast it was changing, in ticks. */
const lagLooks = 1;
/** Changes nearer each other than the lag are each other's: so many deep, and what is older is gone. */
const lagDeep = 3;
/** Speeding up by this much (meters a second, a second) leans a Spartan all the way: what the game speeds one up by. INFERRED. */
const leansFully = 33;
/** The hips' bone, which turns with the way they run. */
const hips = 'b_pelvis';

/** What a clips file says of a clip that is needed here. */
export interface PoseFacts { adds: boolean, aims: [number, number][] | null }

const aimWays = ['front', 'left', 'back', 'right'] as const;

/** The weapon classes' clips as poses, all in the bones' order of the first of them. */
export interface PoseLibrary {
  bones: PoseBones | null,
  clips: Map<string, PoseClip>,
  aims: Map<string, AimGrid>,
  /** The lean ahead, back, left and right: a set each. */
  leans: Extras | null,
}
export const poseLibrary = (): PoseLibrary => ({ bones: null, clips: new Map(), aims: new Map(), leans: null });

/** Adds a file's clips to a library. */
export function readPoses(library: PoseLibrary, root: Object3D, clips: ReadonlyMap<string, AnimationClip>, facts: ReadonlyMap<string, PoseFacts>, rate = 30): void {
  library.bones ??= poseBones(root);
  for (const [name, clip] of clips) {
    const { adds, aims } = facts.get(name) ?? { adds: false, aims: null };
    const read = poseClip(library.bones, clip, adds);
    library.clips.set(name, read);
    if (!adds || !aims) continue;
    if (name.startsWith('lean:')) library.leans = leansOf(read, aims, rate);
    else library.aims.set(name, aimGrid(read, aims, rate));
  }
}

/** The four ways of a lean, out of an overlay's keys. */
function leansOf(clip: PoseClip, aims: readonly [number, number][], rate: number): Extras {
  const nearest = (left: number) => {
    const apart = ([way, up]: readonly [number, number]) => Math.abs(up) * 4 + Math.abs(((way - left + 540) % 360) - 180);
    return aims.reduce((best, aim, i) => (apart(aim) < apart(aims[best]) ? i : best), 0);
  };
  return extrasOf(clip, [0, 180, 90, -90].map(way => nearest(way) / rate));
}

/** Makes poses for a replay's Spartans out of a library. One maker for all of them: what it works in is its own. */
export function spartanPoser(library: PoseLibrary) {
  const scratch: Pose[] = [];
  const lent = (depth: number) => scratch[depth] ??= poseOf(library.bones!.names.length);
  const lags = new WeakMap<ReplayLife, Map<number, Lag | null>>();
  const degrees = 180 / Math.PI;

  /** Mixes a body's layers, whose shares add to 1. */
  const mix = (layers: readonly ClipLayer[], into: Pose) => {
    let had = 0;
    for (const { clip, weight, time } of layers) {
      const found = library.clips.get(clip);
      if (!found) continue;
      had += weight;
      if (had === weight) sampleClip(found, time, into);
      else {
        sampleClip(found, time, lent(0));
        mixPose(into, lent(0), weight / had);
      }
    }
    return had > 0;
  };

  /** The body at a tick as one of a plan's changes has it, with what is left of the one before. */
  const body = (plan: BodyPlan, change: number, tick: number, tickRate: number, into: Pose, deep: number): boolean => {
    if (!mix(plan.layers(tick, change), into)) return false;
    const from = plan.changes[change].tick;
    const since = (tick - from) / tickRate;
    if (change === 0 || deep === lagDeep || since >= lagSeconds) return true;
    const known = lags.get(plan.life) ?? new Map<number, Lag | null>();
    lags.set(plan.life, known);
    let lag = known.get(change);
    if (lag === undefined) {
      const [was, before, now] = [0, 1, 2].map(() => poseOf(library.bones!.names.length));
      const read = body(plan, change - 1, from, tickRate, was, deep + 1) && body(plan, change - 1, from - lagLooks, tickRate, before, deep + 1) && mix(plan.layers(from, change), now);
      lag = read ? lagOf(was, before, lagLooks / tickRate, now, lagSeconds) : null;
      known.set(change, lag);
    }
    if (lag) addLag(into, lag, since);
    return true;
  };

  /** Lays the poses for an aim over the body: standing's, and running's for the ways nearest theirs; in the air, the air's. */
  const aimed = (into: Pose, weapon: WeaponClass, posing: Posing, left: number, up: number) => {
    const grid = (action: string) => library.aims.get(`combat:${weapon}:${action}`);
    const lay = (found: AimGrid | undefined, share: number) => { if (found && share > 0.01) addAim(into, found, left, up, share); };
    const still = grid('aim_still_up');
    lay(grid('aim_airborne_arc_up') ?? still, posing.flying);
    const floor = 1 - posing.flying;
    lay(still, floor * (1 - posing.moving));
    const turned = (((posing.direction % 360) + 360) % 360) / 90;
    const [from, share] = [Math.floor(turned) % 4, turned % 1];
    for (const [way, part] of [[from, 1 - share], [(from + 1) % 4, share]]) lay(grid(`aim_locomote_run_${aimWays[way]}_up`) ?? still, floor * posing.moving * part);
  };

  return {
    /** Whether a class has the game's poses for an aim: without them the chest is turned by hand (replayBody.ts). */
    aims: (weapon: WeaponClass): boolean => library.aims.has(`combat:${weapon}:aim_still_up`),
    /** Writes a Spartan's pose. `weapon` is the class whose clips pose them. False when there is no clip to pose them by. */
    pose(posing: Posing, weapon: WeaponClass, tick: number, tickRate: number, into: Pose): boolean {
      const { body: plan, change, gains } = posing;
      if (!library.bones || !body(plan, plan.at, tick, tickRate, into, 0)) return false;
      if (library.leans) {
        const [ahead, left] = gains.map(gain => Math.max(-1, Math.min(1, gain / leansFully)) * (1 - posing.flying));
        // Both at once no further than either all the way
        const most = Math.max(1, Math.abs(ahead) + Math.abs(left));
        addExtras(into, library.leans, [ahead > 0 ? 0 : 1, left > 0 ? 2 : 3], [Math.abs(ahead) / most, Math.abs(left) / most]);
      }
      for (const { clip, weight, time, replacement } of posing.layers) {
        const found = replacement ? library.clips.get(clip) : undefined;
        if (!found) continue;
        sampleClip(found, time, lent(0));
        mixPose(into, lent(0), weight, found.posed);
      }
      if (!library.aims.has(`combat:${weapon}:aim_still_up`)) return true;
      aimed(into, weapon, posing, -change.turn * degrees, change.pitch * degrees);
      // The hips turn to the way they run about the upright, which is the way up of the bone they hang from
      const o = library.bones.names.indexOf(hips) * 4;
      if (o < 0) return true;
      const [s, c] = [Math.sin(change.turn / 2), Math.cos(change.turn / 2)];
      const [x, y, z, w] = into.turns.subarray(o, o + 4);
      into.turns.set([c * x - s * y, c * y + s * x, c * z + s * w, c * w - s * z], o);
      return true;
    },
  };
}
