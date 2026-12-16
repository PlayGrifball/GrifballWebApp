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
  /** Meters gone this life, and meters a second now. */
  walked: number,
  speed: number,
  /** Which way they move, in degrees left of the way they face (0 ahead, 90 left, 180 back, -90 right). */
  direction: number,
  /** Meters above the floor. */
  height: number,
  /** Seconds since they last swung, jumped and thrust; null when not lately. */
  swing: number | null,
  jump: number | null,
  thrust: number | null,
}

/** Slower than the first they stand; faster than the second they only move. */
const standBelow = 0.4;
const moveFrom = 1.2;
/** Lower than the first they are on the floor; higher than the second, in the air. */
const floorBelow = 0.25;
const airFrom = 0.6;
/** The speeds (m/s) a walk gives way to a run between, and a run to a sprint. */
const walkUntil = 3.4;
const runFrom = 5.4;
const runUntil = 7.2;
const sprintFrom = 8;
/** A sprint is only ever straight ahead: this many degrees either side. */
const sprintWithin = 35;
/** How long a thrust's clip and a swing are shown, and how long each takes to give way, in seconds. */
export const thrustSeconds = 0.6;
export const swingShown = 1.3;
const swingIn = 0.08;
const swingOut = 0.3;
const thrustOut = 0.15;
/** Where in the airborne clip a player is who is in the air with no jump to time it by (a fall, a launch). */
const midAir = 0.9;

/** The eight ways a walk and a run are made for, by their degrees left of ahead. */
const directions: readonly [string, number][] = [
  ['front', 0], ['frontleft', 45], ['left', 90], ['backleft', 135], ['back', 180], ['backright', -135], ['right', -90], ['frontright', -45],
];

/** 0 at or below `from`, 1 at or above `to`, straight between. */
function ramp(value: number, from: number, to: number): number {
  return Math.max(0, Math.min(1, (value - from) / (to - from)));
}

/** The difference between two directions in degrees, 0 to 180. */
function apart(a: number, b: number): number {
  const d = Math.abs(a - b) % 360;
  return d > 180 ? 360 - d : d;
}

/** The two made directions nearest a way of moving, with how much of each (they add to 1). */
export function nearestDirections(direction: number): [string, number][] {
  const near = directions.map(([name, at]) => [name, apart(direction, at)] as [string, number]).sort((a, b) => a[1] - b[1]).slice(0, 2);
  // The made directions are 45 degrees apart: one right on it takes it all
  return near.map(([name, off]) => [name, 1 - off / 45] as [string, number]).filter(([, share]) => share > 0.001);
}

/**
 * The clips that make a player's pose at a moment. `facts` are the clips the weapon class's file has: one it lacks
 * is left out (the others still add up, since the mixer shares the pose out among those playing).
 */
export function animationLayers(weapon: WeaponClass, facts: ReadonlyMap<string, ClipFacts>, motion: Motion): ClipLayer[] {
  const layers: ClipLayer[] = [];
  const named = (mode: string, action: string) => `${mode}:${weapon}:${action}`;
  const add = (clip: string, weight: number, time: (clip: ClipFacts) => number) => {
    const fact = facts.get(clip);
    if (!fact || weight <= 0.001) return;
    // A clip of a single pose has no length to be anywhere in
    const at = fact.duration > 0 ? Math.max(0, Math.min(time(fact), fact.duration)) : 0;
    layers.push({ clip, weight, time: at, replacement: fact.replacement });
  };
  /** Where a moving clip is: as far through its stride as the ground covered says, so feet stay where they land. */
  const stride = (fact: ClipFacts) => fact.speed > 0 ? (motion.walked / fact.speed) % fact.duration : motion.seconds % fact.duration;

  // How much of a thrust's clip is still to play; none when they have not thrust lately
  const thrustLeft = motion.thrust !== null && motion.thrust >= 0 && motion.thrust < thrustSeconds ? thrustSeconds - motion.thrust : 0;
  const thrust = ramp(thrustLeft, 0, thrustOut);
  const air = ramp(motion.height, floorBelow, airFrom) * (1 - thrust);
  const ground = (1 - ramp(motion.height, floorBelow, airFrom)) * (1 - thrust);
  const moving = ramp(motion.speed, standBelow, moveFrom);
  const sprint = apart(motion.direction, 0) <= sprintWithin ? ramp(motion.speed, runUntil, sprintFrom) : 0;
  const run = ramp(motion.speed, walkUntil, runFrom);

  add(named('combat', 'idle'), ground * (1 - moving), fact => motion.seconds % fact.duration);
  add(named('sprint', 'move_front_fast'), ground * moving * sprint, stride);
  for (const [direction, share] of nearestDirections(motion.direction)) {
    add(named('combat', `locomote_run_${direction}`), ground * moving * (1 - sprint) * run * share, stride);
    add(named('combat', `locomote_walk_${direction}`), ground * moving * (1 - sprint) * (1 - run) * share, stride);
  }
  add(named('combat', 'airborne_arc'), air, () => motion.jump ?? midAir);
  add(named('combat', `dodge_${thrustWay(motion.direction)}`), thrust, () => thrustSeconds - thrustLeft);

  const since = motion.swing;
  if (since !== null && since >= 0 && since < swingShown) {
    const clip = swingActions(air > 0.5, moving > 0.5).map(action => named('combat', action)).find(c => facts.has(c));
    if (clip) add(clip, Math.min(ramp(since, 0, swingIn), ramp(swingShown - since, 0, swingOut)), () => since);
  }
  return layers;
}

/** The way a thrust goes, of the four the game has a clip for. */
function thrustWay(direction: number): string {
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
