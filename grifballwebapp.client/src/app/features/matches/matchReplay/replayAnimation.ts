/**
 * Which of the game's own Spartan clips play at a moment of a replay, and how far into each. The clips come from the
 * render service, one file a weapon class (the hammer's, the sword's, the ball's): a whole-body clip for standing,
 * walking and running each way, sprinting, the air and a thrust, and "replacement" clips that take over the bones they
 * pose (a swing). Nothing here keeps time of its own: every clip's place is worked out from the film, so a replay can
 * be scrubbed and played backward.
 */

/** The weapon classes the render service has clips for. */
export type WeaponClass = 'hammer' | 'sword' | 'ball';

/** What a clip's file says of it. */
export interface ClipFacts {
  /** Seconds. */
  duration: number,
  /** Meters a second the game moves a Spartan while it plays; 0 for a clip in place. */
  speed: number,
  /** True for a clip that takes over only the bones it poses. */
  replacement: boolean,
}

/** A clip to play: how much of the pose it gives, and where in it. A replacement's weight is 0 to 1 of its own bones. */
export interface ClipLayer {
  clip: string,
  weight: number,
  time: number,
  replacement: boolean,
}

/** What the film says of a player at a moment, in the units the clips are in. */
export interface Motion {
  /** Seconds into the film. */
  seconds: number,
  /** Strides taken this life (`strideCycles`): its fraction is how far through a stride they are. */
  cycles: number,
  /** Meters a second now. */
  speed: number,
  /** Which way they move, in degrees left of the way they face (0 ahead, 90 left, 180 back, -90 right). */
  direction: number,
  /** Meters from where they stand: 0 on any floor, more in the air. */
  height: number,
  /** Their last swing, when lately: the seconds since, and how high they were and how fast they went as they swung. */
  swing: { since: number, height: number, speed: number } | null,
  /** Seconds since they last jumped and thrust; null when not lately. */
  jump: number | null,
  thrust: number | null,
}

/** Slower than the first they stand; faster than the second they only move. */
export const standBelow = 0.4;
export const moveFrom = 1.2;
/** Lower than the first they are on the floor; higher than the second, in the air. */
const floorBelow = 0.25;
const airFrom = 0.6;
/** The speeds (m/s) a walk gives way to a run between, and a run to a sprint. */
const walkUntil = 3.4;
const runFrom = 5.4;
export const runUntil = 7.2;
export const sprintFrom = 8;
/** A sprint is only ever ahead: all of one within the first of these degrees either side, none of one past the second. */
export const sprintWithin = 30;
export const sprintUntil = 40;
/** How long a thrust's clip and a swing are shown, and how long each takes to give way, in seconds. */
export const thrustSeconds = 0.6;
export const swingShown = 1.3;
const swingIn = 0.08;
const swingOut = 0.3;
const thrustOut = 0.15;
/** Where in the airborne clip a player is who is in the air with no jump to time it by (a fall, a launch). */
const midAir = 0.9;

/** The eight ways a walk and a run are made for, each 45 degrees further left than the one before. */
const directions = ['front', 'frontleft', 'left', 'backleft', 'back', 'backright', 'right', 'frontright'] as const;

/** 0 at or below `from`, 1 at or above `to`, straight between. */
export function ramp(value: number, from: number, to: number): number {
  return Math.max(0, Math.min(1, (value - from) / (to - from)));
}

/** The difference between two directions in degrees, 0 to 180. */
export function apart(a: number, b: number): number {
  const d = Math.abs(a - b) % 360;
  return d > 180 ? 360 - d : d;
}

/** The two made directions nearest a way of moving, the nearer first, with how much of each (they add to 1). */
export function nearestDirections(direction: number): [string, number][] {
  const turned = (((direction % 360) + 360) % 360) / 45;
  const from = Math.floor(turned);
  const share = turned - from;
  const near: [string, number][] = [[directions[from % 8], 1 - share], [directions[(from + 1) % 8], share]];
  // One right on a made direction takes it all
  return near.filter(([, part]) => part > 0.001).sort((a, b) => b[1] - a[1]);
}

/**
 * Which way a player moves against the way they face, in degrees to their left (-180 to 180). Ahead when the film
 * tells no course or no aim.
 */
export function directionOf(course: number | null, yaw: number | null): number {
  if (course === null || yaw === null) return 0;
  const turned = ((course - yaw) * 180) / Math.PI;
  return ((((turned + 180) % 360) + 360) % 360) - 180;
}

/** A clip a pose wants, with its share of the pose: the first of `clips` the file has is played. */
type Wanted = [share: number, clips: string[]];

/**
 * The moving clips for a speed and a direction, whose shares add to 1: a sprint, and a run and a walk each of the two
 * nearest directions. Each names what stands in for it in a file without it (a run for a sprint, the walk that way for
 * a run, then the clips ahead): a clip left out would leave its share of the pose to the model's rest pose.
 */
function strides(weapon: WeaponClass, speed: number, direction: number): Wanted[] {
  const named = (action: string) => `combat:${weapon}:${action}`;
  const ahead = [named('locomote_run_front'), named('locomote_walk_front')];
  const sprint = ramp(speed, runUntil, sprintFrom) * (1 - ramp(apart(direction, 0), sprintWithin, sprintUntil));
  const run = ramp(speed, walkUntil, runFrom);
  const wanted: Wanted[] = [[sprint, [`sprint:${weapon}:move_front_fast`, ...ahead]]];
  for (const [way, share] of nearestDirections(direction)) {
    const [running, walking] = [named(`locomote_run_${way}`), named(`locomote_walk_${way}`)];
    wanted.push(
      [(1 - sprint) * run * share, [running, walking, ...ahead]],
      [(1 - sprint) * (1 - run) * share, [walking, running, ahead[1], ahead[0]]]);
  }
  return wanted;
}

/** The first of some clips a file has. */
function firstOf(facts: ReadonlyMap<string, ClipFacts>, clips: readonly string[]): [string, ClipFacts] | null {
  for (const clip of clips) {
    const fact = facts.get(clip);
    if (fact) return [clip, fact];
  }
  return null;
}

/**
 * Meters a stride covers at a speed and a direction: the strides of the clips that play then, by their shares. A clip
 * the file gives no speed is taken as made for the speed it is played at. 0 when the file has no moving clip.
 */
export function strideLength(weapon: WeaponClass, facts: ReadonlyMap<string, ClipFacts>, speed: number, direction: number): number {
  let [length, shares] = [0, 0];
  for (const [share, clips] of strides(weapon, speed, direction)) {
    const fact = firstOf(facts, clips)?.[1];
    if (!fact) continue;
    length += share * (fact.speed > 0 ? fact.speed : speed) * fact.duration;
    shares += share;
  }
  return shares > 0 ? length / shares : 0;
}

/** A life's path as the film has it: its samples' ticks, where they are, and the aim (radians) when the film tells it. */
export interface Path { t: ArrayLike<number>, x: ArrayLike<number>, y: ArrayLike<number>, yaw: ArrayLike<number> | null }

/**
 * The strides taken by each sample of a life, for a weapon class's clips: each stretch of ground adds the strides the
 * clips playing over it take to cover it. Every moving clip is played at this one phase, so two blended together
 * (a walk into a run, one direction into the next) step with the same foot, and a foot stays where it lands. Worked
 * out from the film alone, so it is the same however the replay is scrubbed. `meters` is a meter in the path's units.
 */
export function strideCycles(path: Path, tickRate: number, meters: number, weapon: WeaponClass, facts: ReadonlyMap<string, ClipFacts>): Float64Array {
  const cycles = new Float64Array(path.t.length);
  for (let i = 1; i < cycles.length; i++) {
    const [alongX, alongY] = [path.x[i] - path.x[i - 1], path.y[i] - path.y[i - 1]];
    const gone = Math.hypot(alongX, alongY) / meters;
    const seconds = (path.t[i] - path.t[i - 1]) / tickRate;
    const yaw = path.yaw ? path.yaw[i - 1] : null;
    const length = gone > 0 && seconds > 0 ? strideLength(weapon, facts, gone / seconds, directionOf(Math.atan2(alongY, alongX), yaw)) : 0;
    cycles[i] = cycles[i - 1] + (length > 0 ? gone / length : 0);
  }
  return cycles;
}

/**
 * The clips that make a player's pose at a moment. `facts` are the clips the weapon class's file has. The whole-body
 * clips' weights always add to 1: the mixer gives whatever is missing of a bone's weight to the model's rest pose, so
 * for a clip the file lacks another stands in (the idle at the last), and what is left is shared out.
 */
export function animationLayers(weapon: WeaponClass, facts: ReadonlyMap<string, ClipFacts>, motion: Motion): ClipLayer[] {
  const named = (action: string) => `combat:${weapon}:${action}`;
  const idle = named('idle');
  const body = new Map<string, ClipLayer>();
  const add = (weight: number, clips: readonly string[], time: (clip: ClipFacts) => number) => {
    const found = weight > 0.001 ? firstOf(facts, [...clips, idle]) : null;
    if (!found) return;
    const [clip, fact] = found;
    const had = body.get(clip);
    if (had) {
      had.weight += weight;
      return;
    }
    // The idle keeps the film's time whatever it stands in for; a clip of a single pose has no length to be anywhere in
    const at = clip === idle ? motion.seconds % fact.duration : time(fact);
    body.set(clip, { clip, weight, time: fact.duration > 0 ? Math.max(0, Math.min(at, fact.duration)) : 0, replacement: false });
  };

  // How much of a thrust's clip is still to play; none when they have not thrust lately
  const thrustLeft = motion.thrust !== null && motion.thrust >= 0 && motion.thrust < thrustSeconds ? thrustSeconds - motion.thrust : 0;
  const thrust = ramp(thrustLeft, 0, thrustOut);
  const air = ramp(motion.height, floorBelow, airFrom) * (1 - thrust);
  const ground = (1 - ramp(motion.height, floorBelow, airFrom)) * (1 - thrust);
  const moving = ramp(motion.speed, standBelow, moveFrom);
  const phase = motion.cycles % 1;

  add(ground * (1 - moving), [], () => 0);
  for (const [share, clips] of strides(weapon, motion.speed, motion.direction))
    add(ground * moving * share, clips, fact => phase * fact.duration);
  add(air, [named('airborne_arc')], () => motion.jump ?? midAir);
  add(thrust, [named(`dodge_${thrustWay(motion.direction)}`)], () => thrustSeconds - thrustLeft);

  const layers = [...body.values()];
  const whole = layers.reduce((sum, layer) => sum + layer.weight, 0);
  for (const layer of layers) layer.weight /= whole;
  const swing = swingLayer(weapon, facts, motion.swing);
  return swing ? [...layers, swing] : layers;
}

/**
 * A swing's clip over the body's: chosen by what they were doing as they swung (a jump that lands, or a run that
 * stops, keeps the clip it began with), and gone by the clip's own end when that is sooner than a swing is shown.
 */
function swingLayer(weapon: WeaponClass, facts: ReadonlyMap<string, ClipFacts>, swing: Motion['swing']): ClipLayer | null {
  if (!swing || swing.since < 0) return null;
  const inAir = ramp(swing.height, floorBelow, airFrom) > 0.5;
  const found = firstOf(facts, swingActions(inAir, ramp(swing.speed, standBelow, moveFrom) > 0.5).map(action => `combat:${weapon}:${action}`));
  if (!found) return null;
  const [clip, fact] = found;
  const shown = Math.min(swingShown, fact.duration);
  if (swing.since >= shown) return null;
  const weight = Math.min(ramp(swing.since, 0, swingIn), ramp(shown - swing.since, 0, Math.min(swingOut, shown / 2)));
  return weight > 0.001 ? { clip, weight, time: swing.since, replacement: fact.replacement } : null;
}

/** The way a thrust goes, of the four the game has a clip for. */
export function thrustWay(direction: number): string {
  if (apart(direction, 0) <= 45) return 'front';
  if (apart(direction, 180) <= 45) return 'back';
  return direction > 0 ? 'left' : 'right';
}

/** The swing clips to look for, best first: in the air, on the move (the legs keep running under it), or standing. */
function swingActions(inAir: boolean, moving: boolean): string[] {
  const rest = ['melee_lunge', 'melee_strike_1'];
  if (inAir) return ['melee_lunge_airborne', 'melee_lunge_unaimed', ...rest];
  return moving ? ['melee_lunge_unaimed', ...rest] : rest;
}

/** The weapon class a held weapon's clips are: the ball's for whoever carries it, the sword's for a sword, else the hammer's. */
export function weaponClassOf(weapon: string | null, hasBall: boolean): WeaponClass {
  if (hasBall) return 'ball';
  return weapon?.toLowerCase().includes('sword') ? 'sword' : 'hammer';
}

/** What a Spartan holds in its hands: one of the weapons Grifball has, or nothing. */
export type HeldClass = 'hammer' | 'sword' | 'none';

/**
 * What the film says is in a player's hands: nothing for the ball's carrier, for empty hands (the film says so after each
 * swing and between weapons) and for a weapon Grifball does not have (an assault rifle, held a moment on spawning).
 */
export function heldClassOf(weapon: string | null, hasBall: boolean): HeldClass {
  if (hasBall) return 'none';
  const name = weapon?.toLowerCase() ?? '';
  if (name.includes('sword')) return 'sword';
  return name.includes('hammer') ? 'hammer' : 'none';
}
