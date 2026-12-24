/**
 * Where the feet come down. The game's moving clips each begin at a place of their own in the stride (a sprint's left
 * foot is down a seventh of a stride before a run's), so two blended together have to be set to the same footfall first;
 * and where a foot stands in a clip says where on the court it has to stay until it lifts.
 */
import { ClipFacts, firstOf, strides, WeaponClass } from './replayAnimation';
import { along, motionAt, MotionTrack } from './replayMotion';

type Three = typeof import('three');
type Object3D = InstanceType<Three['Object3D']>;
type AnimationClip = InstanceType<Three['AnimationClip']>;

/** How a moving clip's feet come down. */
export interface Footfall {
  /** How far through the clip (0 to 1) the left foot is in the middle of its stand; the right one's is half a stride on. */
  middle: number,
  /** Where each foot (its ball) then is, ahead of and to the left of the body, in meters. */
  left: [number, number],
  right: [number, number],
  /** How much of the stride a foot stands. */
  stands: number,
}

const looks = 32;
/** A foot this near its lowest (meters) stands. */
const standsWithin = 0.03;

/** The middle of the stretch (which may run over the end) in which a foot is on the floor, and its length, as shares of the clip. */
export function standOf(heights: readonly number[]): { middle: number, length: number } {
  const lowest = Math.min(...heights);
  const count = heights.length;
  const down = heights.map(h => h < lowest + standsWithin);
  let best = { from: 0, length: 0 };
  for (let from = 0; from < count; from++) {
    if (!down[from] || (down[(from + count - 1) % count] && from > 0)) continue;
    let length = 0;
    while (length < count && down[(from + length) % count]) length++;
    if (length > best.length) best = { from, length };
  }
  return { middle: ((best.from + (best.length - 1) / 2) / count) % 1, length: best.length / count };
}

/** The footfalls of the idle (where its feet stand) and of each moving clip of a file, read from the file's own skeleton as each clip poses it. */
export function footfallsOf(THREE: Three, skeleton: Object3D, clips: ReadonlyMap<string, AnimationClip>, facts: ReadonlyMap<string, ClipFacts>): Map<string, Footfall> {
  const found = new Map<string, Footfall>();
  const toes = [skeleton.getObjectByName('b_l_toe'), skeleton.getObjectByName('b_r_toe')];
  const [leftToe, rightToe] = toes;
  if (!leftToe || !rightToe) return found;
  const mixer = new THREE.AnimationMixer(skeleton);
  const at = new THREE.Vector3();
  for (const [name, clip] of clips) {
    const stands = name.endsWith(':idle');
    if (!stands && (!/:(locomote_|move_front)/.test(name) || (facts.get(name)?.speed ?? 0) <= 0)) continue;
    const action = mixer.clipAction(clip).play();
    const places = [leftToe, rightToe].map(() => [] as [number, number, number][]);
    for (let i = 0; i < looks; i++) {
      action.time = (clip.duration * i) / looks;
      mixer.update(0);
      [leftToe, rightToe].forEach((toe, foot) => {
        toe.getWorldPosition(at);
        places[foot].push([at.x, -at.z, at.y]);
      });
    }
    action.stop();
    const [left, right] = places.map(foot => standOf(foot.map(place => place[2])));
    // The two feet's middles are half a stride apart but for the clip's own unevenness: shared between them
    const uneven = ((right.middle - left.middle + 1.5) % 1) - 1;
    const between = (left.middle + (uneven + (uneven < -0.5 ? 1 : 0)) / 2 + 1) % 1;
    const middle = stands ? 0 : between;
    const place = (foot: number, share: number): [number, number] => {
      const [ahead, side] = places[foot][Math.round(((share + 1) % 1) * looks) % looks];
      return [ahead, side];
    };
    found.set(name, { middle, left: place(0, middle), right: place(1, middle + 0.5), stands: (left.length + right.length) / 2 });
  }
  mixer.uncacheRoot(skeleton);
  return found;
}

/** The most strides a second legs take: faster than that they are thrown or thrust, not running. */
const fastestStrides = 2.6;

/** Meters a stride covers (as the clips that play then have it) at a point of a track, and the strides a second that makes. */
function cadence(weapon: WeaponClass, facts: ReadonlyMap<string, ClipFacts>, speed: number, direction: number, sprint: number, moving: number): number {
  let [length, shares] = [0, 0];
  for (const [share, clips] of strides(weapon, speed, direction, sprint)) {
    const fact = firstOf(facts, clips)?.[1];
    if (!fact) continue;
    length += share * (fact.speed > 0 ? fact.speed : speed) * fact.duration;
    shares += share;
  }
  // Without the slow paces' clips a slow step is a walk's with standing mixed into it, and so shorter
  const whole = facts.has(`combat:${weapon}:locomote_walkslow_front`) ? 1 : Math.max(moving, 0.1);
  return shares > 0 && length > 0 ? Math.min(fastestStrides, (speed * shares) / (length * whole)) : 0;
}

/** The strides taken by each point of a track: each clip playing covers its own ground, and all of them step together. A left foot is down at each whole one. */
export function strideTrack(track: MotionTrack, tickRate: number, weapon: WeaponClass, facts: ReadonlyMap<string, ClipFacts>): Float64Array {
  const cycles = new Float64Array(track.x.length);
  for (let i = 1; i < cycles.length; i++) {
    const [ahead, left] = [(track.ahead[i] + track.ahead[i - 1]) / 2, (track.left[i] + track.left[i - 1]) / 2];
    cycles[i] = cycles[i - 1] + (cadence(weapon, facts, Math.hypot(ahead, left), (Math.atan2(left, ahead) * 180) / Math.PI, track.sprint[i], track.moving[i]) * track.step) / tickRate;
  }
  return cycles;
}

/** A foot that stands: where on the court (the track's feet), and how firmly it is held there (1 through its stand, less as it comes down and lifts); and how much higher than its clip a swinging one is carried, in meters. */
export interface Stand { x: number, y: number, hold: number, lift: number }

/** How long before and after its stand a foot is led to its place and let go of it, in strides. */
const leadStrides = 0.14;
/** How high a foot is carried through a step made half standing (meters): the idle mixed into it keeps it on the floor. */
const stepLift = 0.09;

/** The tick a track has taken so many strides by; null when it never does. */
function tickOfStride(track: MotionTrack, cycles: Float64Array, stride: number): number | null {
  if (stride < cycles[0] || stride > cycles[cycles.length - 1]) return null;
  let [low, high] = [0, cycles.length - 1];
  while (high - low > 1) {
    const middle = (low + high) >> 1;
    if (cycles[middle] < stride) low = middle;
    else high = middle;
  }
  const rise = cycles[high] - cycles[low];
  return track.from + (low + (rise > 0 ? (stride - cycles[low]) / rise : 0)) * track.step;
}

/**
 * Where a player's left or right foot stands at a tick: the spot it is over in the middle of its stand, worked out
 * from how they move then, whichever moment is asked about. Null when no clip says.
 */
export function standAt(foot: 'left' | 'right', track: MotionTrack, cycles: Float64Array, tick: number, tickRate: number, metersPerFoot: number,
  weapon: WeaponClass, facts: ReadonlyMap<string, ClipFacts>, falls: ReadonlyMap<string, Footfall>): Stand | null {
  const offset = foot === 'left' ? 0 : 0.5;
  const stride = along(track, cycles, tick);
  const step = Math.round(stride - offset) + offset;
  const middle = tickOfStride(track, cycles, step);
  if (middle === null) return null;
  const then = motionAt(track, middle, tickRate);
  let [ahead, left, stands, shares] = [0, 0, 0, 0];
  const turned = lowerTurn(then.sprint, then.direction);
  for (const [share, clips] of strides(weapon, then.speed, then.direction, then.sprint)) {
    const found = firstOf(facts, clips);
    const fall = found && falls.get(found[0]);
    if (!fall) continue;
    ahead += share * fall[foot][0];
    left += share * fall[foot][1];
    stands += share * fall.stands;
    shares += share;
  }
  if (shares < 0.5) return null;
  // Slower than a walk, the feet come down between where a stride has them and where they stand
  const still = falls.get(`combat:${weapon}:idle`);
  const moving = still ? then.moving : 1;
  ahead = ahead * moving + (still ? still[foot][0] * (1 - moving) * shares : 0);
  left = left * moving + (still ? still[foot][1] * (1 - moving) * shares : 0);
  const standing = stands / shares / 2;
  const past = Math.abs(stride - step) - standing;
  const hold = 1 - Math.max(0, Math.min(1, past / leadStrides));
  // Highest half a stride from its stands, and only while the pose is part stride and part standing
  const swung = past > 0 ? Math.sin((Math.PI / 2) * Math.min(1, past / (0.5 - standing))) : 0;
  const moves = along(track, track.moving, tick);
  const lift = still ? stepLift * swung * 4 * moves * (1 - moves) : 0;
  const yaw = then.body + turned;
  const [cos, sin] = [Math.cos(yaw), Math.sin(yaw)];
  const feet = 1 / shares / metersPerFoot;
  return { x: then.x + (ahead * cos - left * sin) * feet, y: then.y + (ahead * sin + left * cos) * feet, hold: hold * hold * (3 - 2 * hold), lift };
}

/** The furthest the hips turn from the way the lower body faces to run the way they go, in degrees. */
const furthestTurn = 50;

/** How far the hips are turned to the left (radians) so that a sprint (as much of one as they are in), which the game has only ahead, goes the way they go. */
export function lowerTurn(sprint: number, direction: number): number {
  return (sprint * Math.max(-furthestTurn, Math.min(furthestTurn, direction)) * Math.PI) / 180;
}
