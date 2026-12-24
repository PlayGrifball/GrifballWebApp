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
  /** How far through a moving clip (0 to 1) its left foot is in the middle of its stand (replayStride.ts); 0 when not told. */
  middle?: number,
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
  /** Strides taken this life (replayStride.ts): its fraction is how far through a stride they are. */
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
  /** The flight they are in, told from its start and its end (replayMotion.ts): how much of the pose it has and how far through it they are. `height` and `jump` tell of it when not given. */
  air?: { weight: number, through: number } | null,
  /** How much of a sprint they are in, and how much they go over the floor faster than anyone runs; told by `speed` and `direction` when not given. */
  sprint?: number,
  thrown?: number,
  /** How much they move rather than stand; told by `speed` when not given (then nearly all at once). */
  moving?: number,
  /** Which way their thrust went, in degrees left of the way they faced; `direction` when not given. */
  thrustDirection?: number,
  /** What they are doing, when it is told as one thing (replayActs.ts): then all of the pose is that, and the clips above only choose within it. */
  act?: Act,
  /** Seconds since they stopped, for `settle`. */
  since?: number,
  /** Seconds since what they hold changed to this; null or left out when not lately. */
  ready?: number | null,
}

/** The one thing a Spartan's body is doing, of those the game has clips of their own for. `settle`: the feet put right after a stop. */
export type Act = 'still' | 'settle' | 'move' | 'sprint' | 'air' | 'thrust' | 'thrown';

/** Slower than the first they stand; faster than the second they only move. */
export const standBelow = 0.4;
export const moveFrom = 1.2;
/** From this speed (m/s) a stride is a whole one. */
const strideWhole = 2.6;
/** Lower than the first they are on the floor; higher than the second, in the air. */
const floorBelow = 0.25;
const airFrom = 0.6;
/** The speed (m/s) of the game's slow walk, below which its steps are more and more made on the spot. */
const slowWalk = 0.61;
/** The speeds (m/s) a walk gives way to a run between, and a run to a sprint. */
const walkUntil = 3.4;
const runFrom = 5.4;
export const runUntil = 7.2;
export const sprintFrom = 8;
/** A sprint is only ever ahead: all of one within the first of these degrees either side, none of one past the second (the hips turn to go that way: lowerTurn). */
export const sprintWithin = 45;
export const sprintUntil = 65;
/** Faster than the first (m/s) nobody runs: thrust or thrown, they go over the floor as through the air, all of it from the second on. */
const thrownFrom = 11;
const thrownFull = 13.5;
/** How long a thrust's clip and a swing are shown, and how long each takes to give way, in seconds. */
export const thrustSeconds = 0.6;
export const swingShown = 1.3;
const swingIn = 0.08;
const swingOut = 0.3;
const thrustIn = 0.07;
const thrustOut = 0.15;
/** The part of the airborne clip a flight goes through, in seconds: from the feet off the floor to stretched out for it. */
const airClip = [0.12, 2.62] as const;
/** How long drawing what they hold is shown over the body, and how long it takes to come in and to give way. */
const readyShown = 0.7;
const readyIn = 0.06;
const readyOut = 0.2;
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
  if (near[1][1] <= 0.001) return [near[0]];
  return near[0][1] <= 0.001 ? [near[1]] : near.sort((a, b) => b[1] - a[1]);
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

/** The moving clips of a weapon class by their paces and ways, each with what stands in for it in a file without it. */
function pacesOf(weapon: WeaponClass) {
  const named = (action: string) => `combat:${weapon}:${action}`;
  const [run, walk] = [named('locomote_run_front'), named('locomote_walk_front')];
  const ways: Record<string, { runs: string[], walks: string[], slows: string[] }> = {};
  for (const way of directions) {
    const [running, walking] = [named(`locomote_run_${way}`), named(`locomote_walk_${way}`)];
    ways[way] = { runs: [running, walking, run, walk], walks: [walking, running, walk, run], slows: [named(`locomote_walkslow_${way}`), walking, running, walk, run] };
  }
  return { sprints: [`sprint:${weapon}:move_front_fast`, run, walk], ways, onTheSpot: [named('locomote_walk_inplace'), named('locomote_walkslow_front'), walk, run] };
}
const paces = { hammer: pacesOf('hammer'), sword: pacesOf('sword'), ball: pacesOf('ball') };

/**
 * The moving clips for a speed and a direction, whose shares add to 1: a sprint, and a run and a walk each of the two
 * nearest directions; slower than a walk, the slow walk, and the steps on the spot. Each names what stands in for it in a file without it (a run for a sprint, the walk that way for
 * a run, then the clips ahead): a clip left out would leave its share of the pose to the model's rest pose.
 */
export function strides(weapon: WeaponClass, speed: number, direction: number, sprint = sprintShare(speed, direction)): Wanted[] {
  const { sprints, ways, onTheSpot } = paces[weapon];
  const run = ramp(speed, walkUntil, runFrom);
  const slow = 1 - ramp(speed, slowWalk, walkUntil);
  const onSpot = 1 - ramp(speed, 0, slowWalk);
  const wanted: Wanted[] = [[sprint, sprints]];
  for (const [way, share] of nearestDirections(direction)) {
    const { runs, walks, slows } = ways[way];
    wanted.push(
      [(1 - sprint) * run * share, runs],
      [(1 - sprint) * (1 - run) * (1 - slow) * share, walks],
      [(1 - sprint) * slow * (1 - onSpot) * share, slows]);
  }
  wanted.push([(1 - sprint) * slow * onSpot, onTheSpot]);
  return wanted;
}

/** How much of a sprint a speed and a direction are. */
export function sprintShare(speed: number, direction: number): number {
  return ramp(speed, runUntil, sprintFrom) * (1 - ramp(apart(direction, 0), sprintWithin, sprintUntil));
}

/** How much of a pose is a stride's at a speed: slower than a walk, a stride is shorter by as much standing as is mixed into it. */
export function movingShare(speed: number): number {
  return ramp(speed, standBelow / 2, strideWhole);
}

/** How much a speed is more than anyone runs at: thrust, or thrown by a blow. */
export function thrownShare(speed: number): number {
  return ramp(speed, thrownFrom, thrownFull);
}

/** The first of some clips a file has. */
export function firstOf(facts: ReadonlyMap<string, ClipFacts>, clips: readonly string[]): [string, ClipFacts] | null {
  for (const clip of clips) {
    const fact = facts.get(clip);
    if (fact) return [clip, fact];
  }
  return null;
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
  const { act } = motion;
  /** All or nothing of the pose, when they are doing one thing. */
  const does = (one: Act, told: () => number) => act === undefined ? told() : Number(act === one);
  const thrust = does('thrust', () => Math.min(ramp(thrustLeft, 0, thrustOut), ramp(motion.thrust ?? 0, 0, thrustIn)));
  const flying = does('air', () => motion.air === undefined ? ramp(motion.height, floorBelow, airFrom) : motion.air?.weight ?? 0);
  const air = flying * (1 - thrust);
  const thrown = (1 - flying) * (1 - thrust) * does('thrown', () => motion.thrown ?? thrownShare(motion.speed));
  const ground = (1 - flying) * (1 - thrust) - thrown;
  const sprint = act === undefined ? motion.sprint : Number(act === 'sprint');
  const moving = sprint === 1 ? 1 : does('move', () => motion.moving ?? ramp(motion.speed, standBelow, moveFrom));
  const phase = motion.cycles % 1;

  add(ground * (1 - moving), act === 'settle' ? [named('idle_reset')] : [], () => motion.since ?? 0);
  for (const [share, clips] of strides(weapon, motion.speed, motion.direction, sprint))
    add(ground * moving * share, clips, fact => ((phase + (fact.middle ?? 0)) % 1) * fact.duration);
  add(air, [named('airborne_arc')], () => motion.air ? airClip[0] + (airClip[1] - airClip[0]) * motion.air.through : motion.jump ?? midAir);
  add(thrust, [named(`dodge_${thrustWay(motion.thrustDirection ?? motion.direction)}`)], () => thrustSeconds - thrustLeft);
  add(thrown, [named('airborne_arc')], () => midAir);

  const layers = [...body.values()];
  const whole = layers.reduce((sum, layer) => sum + layer.weight, 0);
  for (const layer of layers) layer.weight /= whole;
  const over = swingLayer(weapon, facts, motion.swing) ?? readyLayer(weapon, facts, motion.ready ?? null);
  return over ? [...layers, over] : layers;
}

/** Drawing what they hold, over the body's clips, for a moment after it changed. */
function readyLayer(weapon: WeaponClass, facts: ReadonlyMap<string, ClipFacts>, since: number | null): ClipLayer | null {
  const clip = `combat:${weapon}:ready`;
  const fact = facts.get(clip);
  if (since === null || since < 0 || !fact) return null;
  const shown = Math.min(readyShown, fact.duration);
  const weight = Math.min(ramp(since, 0, readyIn), ramp(shown - since, 0, readyOut));
  return weight > 0.001 ? { clip, weight, time: since, replacement: true } : null;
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
