/**
 * Which of the game's own first-person clips play when the theater looks through a player's eyes, and how far into each.
 * The clips come from the render service, one file a weapon class (the hammer's, the sword's, the ball's), and play on the
 * player's own first-person arms: a pose to stand in (`hold`), whole-pose actions (a strike, a lunge, a thruster move,
 * drawing a weapon, a throw, a sprint) and overlays added over them (walking, a landing). As for the whole Spartans
 * (replayAnimation.ts), nothing here keeps time of its own: every clip's place and weight is worked out from the film, so a
 * paused replay holds its pose and a scrubbed one is posed at once. A crossfade is a weight that rises over the first
 * `crossfade` seconds of an action and falls over its last.
 */
import { apart, directionOf, ramp, standBelow, moveFrom, runUntil, sprintFrom, sprintUntil, sprintWithin, thrustWay, WeaponClass } from './replayAnimation';
import { carrierAt, PlayerMoment, Replay, ReplayAction, ReplayLife, weaponAt } from './replayFile';

/** What a first-person clip's file says of it (its `extras`). */
export interface FirstPersonClipFacts {
  /** Seconds; 0 for a pose of one key. */
  duration: number,
  /** `base`: a whole pose. `overlay`: added over the base pose (as the difference from `rest`). `rest`: the bind pose. */
  layer: 'base' | 'overlay' | 'rest',
}

/** A clip to play: how much of the pose it gives, where in it, and whether it is added over the others. */
export interface FirstPersonLayer {
  clip: string,
  weight: number,
  time: number,
  additive: boolean,
}

/** What the film says a player is doing, in the units the clips are in: what the first-person clips are chosen by. */
export interface FirstPersonMotion {
  /** Seconds into the film: where the loops are. */
  seconds: number,
  /** Meters a second, and which way they move against the way they face (degrees to their left). */
  speed: number,
  direction: number,
  /** Their last swing while its clip may still play: the seconds since, which of their life's swings it is (1 the first), and whether they were in the air. */
  swing: { since: number, count: number, airborne: boolean } | null,
  /** Their last thrust (a thruster's evade), and which way it went (degrees to their left). */
  thrust: { since: number, direction: number } | null,
  /** Their last landing, and whether it was from high enough to be a hard one. */
  landing: { since: number, hard: boolean } | null,
  /** When what they hold last changed to what they hold now (drawing it), and whether it was the first thing they held this life. */
  ready: { since: number, initial: boolean } | null,
  /** Seconds since the start of throwing the ball (negative before it); null when they did not throw it lately. */
  thrown: number | null,
}

/** How long an action takes to come in, and to give way at its end, in seconds: the clips' crossfade. */
export const crossfade = 0.15;
/** How far into the ball's throw (seconds) the ball leaves the hand: where the hand moves forward fastest in the game's clip. */
export const throwRelease = 0.37;
/** How long before a carry ends a throw may be told from a carry that ends otherwise: the ball loose within this many ticks of its end, the thrower alive. */
const throwWithinTicks = 6;
/** A fall from higher than this (meters) lands hard. */
const hardFrom = 3;
/** Lower than this (meters) they are on the floor; higher than the second, in the air (replayAnimation's bounds, as feet are told apart there). */
const floorBelow = 0.25;
const airFrom = 0.6;
/** How far back a landing is looked for, in seconds: no landing clip is longer. */
const landingWithin = 2.5;

/** The first of some clips a file has. */
function firstOf(facts: ReadonlyMap<string, FirstPersonClipFacts>, clips: readonly string[]): string | null {
  return clips.find(clip => facts.has(clip)) ?? null;
}

/** An action that plays once: from `since` seconds ago, for its clip's length. */
interface Action { clip: string, since: number }

/** The weight an action has `since` seconds into a clip `duration` long: in and out over the crossfade (less for a short clip). */
function actionWeight(since: number, duration: number): number {
  if (since < 0 || since >= duration) return 0;
  const fade = Math.min(crossfade, duration / 2);
  return Math.min(ramp(since, 0, fade), ramp(duration - since, 0, fade));
}

/** The clips a swing plays, best first: the sword lunges (in the air, its airborne lunge), the hammer and the ball strike, each swing the other strike. */
function swingClips(weapon: WeaponClass, swing: NonNullable<FirstPersonMotion['swing']>): string[] {
  if (weapon === 'sword') return swing.airborne ? ['melee_lunge_airborne', 'melee_lunge'] : ['melee_lunge', 'melee_lunge_airborne'];
  const [first, second] = ['melee_strike_1', 'melee_strike_2'];
  return swing.count % 2 === 0 ? [second, first] : [first, second];
}

/** The once-off actions a moment has, oldest first, each with the clip the file has for it. */
function actionsOf(weapon: WeaponClass, facts: ReadonlyMap<string, FirstPersonClipFacts>, motion: FirstPersonMotion): Action[] {
  const actions: Action[] = [];
  const add = (since: number | undefined, clips: readonly string[]) => {
    const clip = since === undefined ? null : firstOf(facts, clips);
    if (clip !== null) actions.push({ clip, since: since! });
  };
  add(motion.ready?.since, motion.ready?.initial ? ['ready_initial', 'ready'] : ['ready']);
  add(motion.thrust?.since, motion.thrust ? [`evade_${thrustWay(motion.thrust.direction)}`] : []);
  add(motion.swing?.since, motion.swing ? swingClips(weapon, motion.swing) : []);
  add(motion.thrown ?? undefined, ['throw_weapon']);
  // The latest last: it takes over from the others
  return actions.sort((a, b) => b.since - a.since);
}

/**
 * The first-person clips that make a player's pose at a moment, for a weapon class whose file has `facts`. The base clips'
 * weights add to 1 (the mixer gives what is missing to the rest pose): standing (`hold`, else the game's `idle`), or
 * sprinting ahead (`sprint_loop`) by speed, with each action that is playing taking its weight from those under it as it
 * comes in, so a newer action crossfades from an older one. Overlays (walking by speed, a landing) are added on top.
 */
export function firstPersonLayers(weapon: WeaponClass, facts: ReadonlyMap<string, FirstPersonClipFacts>, motion: FirstPersonMotion): FirstPersonLayer[] {
  const loopTime = (clip: string) => {
    const duration = facts.get(clip)!.duration;
    return duration > 0 ? motion.seconds % duration : 0;
  };
  const { layers: base, sprint } = standing(facts, motion, loopTime);
  let acting = 0;
  for (const action of actionsOf(weapon, facts, motion)) {
    const weight = actionWeight(action.since, facts.get(action.clip)!.duration);
    if (weight <= 0) continue;
    for (const layer of base) layer.weight *= 1 - weight;
    base.push({ clip: action.clip, weight, time: action.since, additive: false });
    acting = 1 - (1 - acting) * (1 - weight);
  }
  // Walking sways the arms, but not through an action or a sprint, which have their own motion
  const walk = ramp(motion.speed, standBelow, moveFrom) * (1 - sprint) * (1 - acting);
  return [...base.filter(layer => layer.weight > 0.001), ...overlays(facts, motion, walk, loopTime)];
}

/** The base clips before any action: standing, or sprinting ahead (a share by speed), and how much of a sprint it is. */
function standing(facts: ReadonlyMap<string, FirstPersonClipFacts>, motion: FirstPersonMotion, loopTime: (clip: string) => number): { layers: FirstPersonLayer[], sprint: number } {
  const layers: FirstPersonLayer[] = [];
  const stand = firstOf(facts, ['hold', 'idle']);
  const sprintClip = firstOf(facts, ['sprint_loop']);
  const sprint = sprintClip === null ? 0 : ramp(motion.speed, runUntil, sprintFrom) * (1 - ramp(apart(motion.direction, 0), sprintWithin, sprintUntil));
  if (stand !== null && sprint < 1) layers.push({ clip: stand, weight: 1 - sprint, time: loopTime(stand), additive: false });
  if (sprintClip !== null && sprint > 0) layers.push({ clip: sprintClip, weight: sprint, time: loopTime(sprintClip), additive: false });
  return { layers, sprint };
}

/** The overlays added over the pose: the walk's sway (`walk` of it) and a landing. */
function overlays(facts: ReadonlyMap<string, FirstPersonClipFacts>, motion: FirstPersonMotion, walk: number, loopTime: (clip: string) => number): FirstPersonLayer[] {
  const added: FirstPersonLayer[] = [];
  const moving = firstOf(facts, ['moving']);
  if (moving !== null && walk > 0.001) added.push({ clip: moving, weight: walk, time: loopTime(moving), additive: true });
  const landing = motion.landing;
  const clip = landing && firstOf(facts, landing.hard ? ['land_hard', 'land_soft'] : ['land_soft', 'land_hard']);
  const weight = landing && clip ? actionWeight(landing.since, facts.get(clip)!.duration) : 0;
  if (landing && clip && weight > 0) added.push({ clip, weight, time: landing.since, additive: true });
  return added;
}

/**
 * The weapon class whose first-person clips a player's arms play: the ball's for its carrier (and through a throw), the
 * sword's or the hammer's for those weapons; null for empty hands and for a weapon Grifball does not have (the assault rifle
 * a player holds a moment on spawning): the game's three first-person graphs all hold something, so there is no pose of
 * empty hands to show, and nothing is drawn.
 */
export function firstPersonClassOf(weapon: string | null, hasBall: boolean): WeaponClass | null {
  if (hasBall) return 'ball';
  const name = weapon?.toLowerCase() ?? '';
  if (name.includes('sword')) return 'sword';
  return name.includes('hammer') ? 'hammer' : null;
}

/** What a player holds at a tick, as firstPersonClassOf tells it. */
function classAt(replay: Replay, player: number, tick: number): WeaponClass | null {
  return firstPersonClassOf(weaponAt(replay, player, tick), carrierAt(replay, tick) === player);
}

/** The actions of one player within a life, by a tick, in tick order. */
function ofLife(actions: readonly ReplayAction[], player: number, life: ReplayLife, tick: number): ReplayAction[] {
  return actions.filter(action => action.player === player && action.tick >= life.t[0] && action.tick <= tick);
}

/** When what the player holds last changed to what they hold now, within this life; and whether they held nothing of Grifball's before it. */
function readyAt(replay: Replay, player: number, life: ReplayLife, tick: number, now: WeaponClass | null): FirstPersonMotion['ready'] {
  if (now === null) return null;
  // Where what they hold can change: a weapon taken out, the ball taken or let go of
  const changes = [
    ...replay.weapons.filter(w => w.player === player).map(w => w.tick),
    ...replay.carries.filter(c => c.player === player).flatMap(c => [c.from, c.to + 1]),
  ].filter(at => at > life.t[0] && at <= tick).sort((a, b) => b - a);
  for (const at of changes) {
    const [before, after] = [classAt(replay, player, at - 1), classAt(replay, player, at)];
    if (before === after) continue;
    const earlier = changes.filter(c => c < at).some(c => classAt(replay, player, c) !== null) || classAt(replay, player, life.t[0]) !== null;
    return { since: (tick - at) / replay.tickRate, initial: !earlier };
  }
  // Holding it since the life began: drawn then
  return { since: (tick - life.t[0]) / replay.tickRate, initial: true };
}

/** The ball thrown by a player lately: the seconds since their throw began (the ball left the hand `release` seconds in). */
export function thrownAt(replay: Replay, player: number, life: ReplayLife, tick: number, release = throwRelease): number | null {
  const lead = release * replay.tickRate;
  for (const carry of replay.carries) {
    if (carry.player !== player) continue;
    const start = carry.to - lead;
    // Not yet begun, or long done (no throw clip is longer than a few seconds)
    if (tick < start || tick > carry.to + 3 * replay.tickRate) continue;
    // A throw: the thrower lives on, and the ball lies loose from about then (a carry that ends in a score or a death is none)
    const lives = life.death === undefined || life.death > carry.to + throwWithinTicks;
    const loose = replay.loose.some(l => Math.abs(l.from - carry.to) <= throwWithinTicks);
    // A score puts the ball back loose at once too: a carry that ends within a second of one is no throw
    const scored = replay.scores.some(s => Math.abs(s.tick - carry.to) <= replay.tickRate);
    if (lives && loose && !scored) return (tick - start) / replay.tickRate;
  }
  return null;
}

/** The player's last landing within a few seconds: when their feet met the floor after being in the air, and how high they had been. */
function landingAt(life: ReplayLife, sample: number, tick: number, tickRate: number, metersPerFoot: number): FirstPersonMotion['landing'] {
  const height = (i: number) => life.above[i] * metersPerFoot;
  for (let i = Math.floor(sample); i > 0 && (tick - life.t[i]) / tickRate <= landingWithin; i--) {
    if (height(i) >= floorBelow || height(i - 1) < airFrom) continue;
    let peak = 0;
    for (let j = i - 1; j >= 0 && height(j) >= floorBelow; j--) peak = Math.max(peak, height(j));
    return { since: (tick - life.t[i]) / tickRate, hard: peak >= hardFrom };
  }
  return null;
}

/**
 * What the film says a player is doing at a moment, for their first-person clips. `metersPerFoot` turns the film's feet
 * into the clips' meters.
 */
export function firstPersonMotion(replay: Replay, moment: PlayerMoment, tick: number, metersPerFoot: number): FirstPersonMotion {
  const { player, life } = moment;
  const swung = moment.swung;
  return {
    seconds: moment.seconds,
    speed: moment.speed * metersPerFoot,
    direction: directionOf(moment.course, moment.yaw),
    swing: swung && {
      since: swung.since,
      count: ofLife(replay.swings, player.id, life, tick).length,
      airborne: swung.height * metersPerFoot >= airFrom,
    },
    thrust: moment.thrust === null ? null : { since: moment.thrust, direction: directionOf(moment.course, moment.yaw) },
    landing: landingAt(life, moment.sample, tick, replay.tickRate, metersPerFoot),
    ready: readyAt(replay, player.id, life, tick, firstPersonClassOf(moment.weapon, moment.hasBall)),
    thrown: thrownAt(replay, player.id, life, tick),
  };
}

/**
 * The weapon class whose clips pose a player's arms at a moment: the ball's through a throw (the ball gone from the hands once
 * it leaves them) for as long as the ball's throw lasts (`throwDuration`, unknown until the ball's clips come), else what
 * they hold (firstPersonClassOf).
 */
export function firstPersonWeapon(motion: FirstPersonMotion, weapon: string | null, hasBall: boolean, throwDuration: number | undefined): WeaponClass | null {
  const throwing = motion.thrown !== null && motion.thrown < (throwDuration ?? 0);
  return throwing ? 'ball' : firstPersonClassOf(weapon, hasBall);
}
