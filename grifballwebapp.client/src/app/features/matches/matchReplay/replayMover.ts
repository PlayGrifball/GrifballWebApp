/**
 * What the film says of a player at a moment, made into what their Spartan is posed by: the motion the game's clips are
 * chosen by (replayAnimation.ts) and what the body does beyond them (replayBody.ts). Each life's motion is smoothed once
 * (replayMotion.ts) and its strides counted once for each set of clips (replayStride.ts), then read at any tick.
 */
import { ActFrom, actsOf } from './replayActs';
import { animationLayers, ClipFacts, ClipLayer, Motion, ramp, swingShown, WeaponClass, weaponClassOf } from './replayAnimation';
import { BodyChange, FootPlace } from './replayBody';
import { thrownAt } from './replayFirstPerson';
import { carrierAt, PlayerMoment, Replay, ReplayLife, weaponAt } from './replayFile';
import { along, eased, motionAt, MotionMoment, motionTrack, MotionTrack, shorter } from './replayMotion';
import { Footfall, lowerTurn, Stand, standAt, strideTrack } from './replayStride';

/** A weapon class's clips as they are read for their strides. */
export interface StrideSet { facts: ReadonlyMap<string, ClipFacts>, falls: ReadonlyMap<string, Footfall> }

/** From this tick on their body does one thing with one weapon class's clips. */
export interface BodyChangeFrom extends ActFrom { weapon: WeaponClass }

/** What poses the whole body: the changes of a life, which of them they are in, and the clips of any of them at any tick (also just after it is over: what the next takes over from). */
export interface BodyPlan {
  life: ReplayLife,
  changes: readonly BodyChangeFrom[],
  at: number,
  layers(tick: number, change: number): ClipLayer[],
}

/** How a Spartan is posed at a moment. */
export interface Posing {
  /** Where they are on the ground, smoothed (the film's feet). */
  x: number,
  y: number,
  layers: ClipLayer[],
  /** The whole body told as one thing after the other, for who mixes the clips by themselves (replayPoser.ts); its replacements are the `layers`' own. */
  body: BodyPlan,
  /** How they speed up, ahead of and to the left of the way their lower body faces, in meters a second a second. */
  gains: [number, number],
  /** How much they move and are in the air: which of the poses for an aim they take. */
  moving: number,
  flying: number,
  direction: number,
  /** They are throwing the ball: nothing is in the hand that lets go of it. */
  throwing: boolean,
  change: BodyChange,
}

/** The furthest the hips are turned from the aim, in radians: past it the chest would face the way the legs do not go. */
const furthestTwist = 1.4;
/** A landing's give at the knees: how far (meters) from a low jump and more a meter fallen, at most; and in seconds how long it goes down and when it is over. */
const dipLeast = 0.05;
const dipMore = 0.045;
const dipMost = 0.2;
const dipDown = 0.07;
const dipOver = 0.36;

/** How far the hips are let down by a landing. */
export function landingDip(landed: MotionMoment['landed']): number {
  if (!landed || landed.since >= dipOver) return 0;
  const deepest = Math.min(dipMost, dipLeast + dipMore * landed.peak);
  return deepest * (landed.since < dipDown ? eased(landed.since, 0, dipDown) : 1 - eased(landed.since, dipDown, dipOver));
}

/** A throw of the ball: its clip (of the ball's, whatever they hold by then), how far into it (seconds) the ball leaves the hand, how long it is shown, and how long it takes to come in and to give way. */
const throwClip = 'combat:ball:throw_ball';
const throwLeaves = 0.12;
const throwShown = 0.62;
const throwIn = 0.06;
const throwOut = 0.22;

/** The clips to pose a weapon class with, and the class they are of. */
export type SetOf = (weapon: WeaponClass) => readonly [WeaponClass, StrideSet];

/** The flight a tick is in, or the last one before it: how far through it they are. */
function flightAt(track: MotionTrack, tick: number): Motion['air'] {
  const flight = track.flights.filter(one => one.from <= tick).at(-1);
  return flight ? { weight: 1, through: Math.max(0, Math.min(1, (tick - flight.from) / (flight.to - flight.from))) } : null;
}
/** Ticks before and after a moment that how they speed up is read over. */
const gainsOver = 6;

/** From this share of moving on, feet come down: less is a shift of weight. */
const stepsFrom = 0.3;
/** How long after a thrust began (ticks) the way it went is read from how they move. */
const thrustTold = 6;

/** Reads a replay's players as their Spartans are to be posed. `metersPerFoot` turns the film's feet into the clips' meters. */
export function playerMover(replay: Replay, metersPerFoot: number) {
  const tracks = new WeakMap<ReplayLife, MotionTrack>();
  const strode = new WeakMap<ReplayLife, Map<StrideSet, Float64Array>>();
  const held = new Map<number, { tick: number, weapon: WeaponClass }[]>();
  const bodies = new WeakMap<ReplayLife, BodyChangeFrom[]>();

  const trackOf = (life: ReplayLife): MotionTrack => {
    let track = tracks.get(life);
    if (!track) {
      track = motionTrack(life, replay.tickRate, metersPerFoot);
      tracks.set(life, track);
    }
    return track;
  };
  const strideOf = (life: ReplayLife, weapon: WeaponClass, set: StrideSet): Float64Array => {
    let sets = strode.get(life);
    if (!sets) {
      sets = new Map();
      strode.set(life, sets);
    }
    let cycles = sets.get(set);
    if (!cycles) {
      cycles = strideTrack(trackOf(life), replay.tickRate, weapon, set.facts);
      sets.set(set, cycles);
    }
    return cycles;
  };
  /** What a player's hands turn to, from which ticks on. */
  const heldBy = (player: number) => {
    let changes = held.get(player);
    if (!changes) {
      const classAt = (tick: number) => weaponClassOf(weaponAt(replay, player, tick), carrierAt(replay, tick) === player);
      const ticks = [0, ...replay.weapons.filter(w => w.player === player).map(w => w.tick), ...replay.carries.filter(c => c.player === player).flatMap(c => [c.from, c.to + 1])];
      changes = [];
      for (const tick of ticks.sort((a, b) => a - b)) {
        const weapon = classAt(tick);
        if (changes.at(-1)?.weapon !== weapon) changes.push({ tick, weapon });
      }
      held.set(player, changes);
    }
    return changes;
  };

  /** What a life's body does, one thing after the other: a new thing in the hands is a change too, for its clips are others. */
  const changesOf = (life: ReplayLife, player: number): BodyChangeFrom[] => {
    let changes = bodies.get(life);
    if (!changes) {
      const thrusts = replay.thrusts.filter(thrust => thrust.player === player).map(thrust => thrust.tick);
      const acts = actsOf(trackOf(life), thrusts, replay.tickRate);
      const hands = heldBy(player);
      const from = life.t[0];
      const ticks = [...new Set([...acts.map(act => act.tick), ...hands.map(hand => hand.tick).filter(tick => tick > from)])].sort((a, b) => a - b);
      changes = ticks.map(tick => ({ tick, act: acts.filter(act => act.tick <= tick).at(-1)!.act, weapon: hands.filter(hand => hand.tick <= tick).at(-1)?.weapon ?? 'hammer' }));
      bodies.set(life, changes);
    }
    return changes;
  };
  /** The whole-body clips of one of a life's changes at a tick. */
  const bodyLayers = (life: ReplayLife, player: number, change: BodyChangeFrom, tick: number, setOf: SetOf): ClipLayer[] => {
    const track = trackOf(life);
    const [weapon, set] = setOf(change.weapon);
    const now = motionAt(track, tick, replay.tickRate);
    const thrust = change.act === 'thrust' ? replay.thrusts.filter(one => one.player === player && one.tick <= change.tick + track.step).at(-1)?.tick ?? change.tick : null;
    return animationLayers(weapon, set.facts, {
      seconds: tick / replay.tickRate, cycles: along(track, strideOf(life, weapon, set), tick), speed: now.speed, direction: now.direction, height: 0, swing: null, jump: null,
      thrust: thrust === null ? null : (tick - thrust) / replay.tickRate,
      thrustDirection: thrust === null ? undefined : motionAt(track, thrust + thrustTold, replay.tickRate).direction,
      air: change.act === 'air' ? flightAt(track, tick) : null, act: change.act, since: (tick - change.tick) / replay.tickRate,
    });
  };

  /** The fastest they go from a tick through a swing: one that begins standing and goes on running is swung on the run, or its legs would stand and slide. */
  const fastest = (track: MotionTrack, from: number): number => {
    let most = 0;
    for (let tick = from; tick <= from + swingShown * replay.tickRate; tick += track.step) most = Math.max(most, Math.hypot(along(track, track.ahead, tick), along(track, track.left, tick)));
    return most;
  };

  const footOf = (stand: Stand | null, moving: number, x: number, y: number, yaw: number): FootPlace | null => {
    if (!stand) return null;
    const [east, north] = [(stand.x - x) * metersPerFoot, (stand.y - y) * metersPerFoot];
    return { ahead: east * Math.cos(yaw) + north * Math.sin(yaw), left: north * Math.cos(yaw) - east * Math.sin(yaw), hold: stand.hold * moving, lift: stand.lift * moving };
  };

  return {
    trackOf,
    /** How many times a player's feet have come down this life, by the clips their legs are posed with; null while they stand or are off the floor. */
    steps(moment: PlayerMoment, weapon: WeaponClass, set: StrideSet): number | null {
      const tick = moment.seconds * replay.tickRate, now = motionAt(trackOf(moment.life), tick, replay.tickRate);
      if (now.moving < stepsFrom || (now.air?.weight ?? 0) > 0.5) return null;
      return Math.floor(along(trackOf(moment.life), strideOf(moment.life, weapon, set), tick) * 2);
    },
    /** How a player is posed, their model facing `yaw`, by a weapon class's clips (which may stand in for those of what they hold). `throws`: the ball's throw, when its clips have come. */
    pose(moment: PlayerMoment, yaw: number, weapon: WeaponClass, set: StrideSet, throws?: ClipFacts, setOf: SetOf = () => [weapon, set]): Posing {
      const { life, player } = moment;
      const tick = moment.seconds * replay.tickRate;
      const track = trackOf(life);
      const cycles = strideOf(life, weapon, set);
      const now = motionAt(track, tick, replay.tickRate);
      // A swing belongs to what they swung: another thing taken into the hands since cuts it short, and is drawn
      const taken = heldBy(player.id).filter(change => change.tick <= tick).at(-1)?.tick ?? 0;
      const swung = moment.swung && tick - moment.swung.since * replay.tickRate >= taken ? moment.swung : null;
      const motion: Motion = {
        seconds: moment.seconds, cycles: along(track, cycles, tick), speed: now.speed, direction: now.direction, sprint: now.sprint, thrown: now.thrown, moving: now.moving, height: moment.height * metersPerFoot,
        swing: swung && { since: swung.since, height: swung.height * metersPerFoot, speed: fastest(track, tick - swung.since * replay.tickRate) },
        jump: moment.jump, thrust: moment.thrust, thrustDirection: moment.thrust === null ? undefined : motionAt(track, tick - moment.thrust * replay.tickRate + thrustTold, replay.tickRate).direction,
        air: now.air, ready: taken > life.t[0] ? (tick - taken) / replay.tickRate : null,
      };
      const thrown = throws ? thrownAt(replay, player.id, life, tick, throwLeaves) : null;
      const throwing = thrown !== null && thrown < throwShown;
      const layers = animationLayers(weapon, set.facts, throwing ? { ...motion, swing: null, ready: null } : motion);
      if (throwing) layers.push({ clip: throwClip, weight: Math.min(ramp(thrown, 0, throwIn), ramp(throwShown - thrown, 0, throwOut)), time: thrown, replacement: true });
      // How much of the pose is a stride's: only then do feet come down and stay
      const moving = layers.reduce((sum, layer) => sum + (set.falls.has(layer.clip) && !layer.clip.endsWith(':idle') ? layer.weight : 0), 0);
      const stepping = Math.min(1, moving * 4);
      const onFloor = layers.reduce((sum, layer) => sum + (set.falls.has(layer.clip) ? layer.weight : 0), 0) * stepping;
      const foot = (which: 'left' | 'right') => stepping < 0.01 ? null
        : footOf(standAt(which, track, cycles, tick, replay.tickRate, metersPerFoot, weapon, set.facts, set.falls), onFloor, now.x, now.y, yaw);
      const turn = shorter(now.body + lowerTurn(now.sprint, now.direction) * moving - yaw);
      const changes = changesOf(life, player.id);
      let at = changes.length - 1;
      while (at > 0 && changes[at].tick > tick) at--;
      const gain = (column: Float64Array) => ((along(track, column, tick + gainsOver) - along(track, column, tick - gainsOver)) * replay.tickRate) / (2 * gainsOver);
      return {
        x: now.x, y: now.y, layers, throwing,
        body: { life, changes, at, layers: (when, change) => bodyLayers(life, player.id, changes[change], when, setOf) },
        gains: [gain(track.ahead), gain(track.left)], moving: now.moving, flying: now.air?.weight ?? 0, direction: now.direction,
        change: {
          turn: Math.max(-furthestTwist, Math.min(furthestTwist, turn)),
          // A sprint looks where it goes: the arms swing, they aim at nothing
          pitch: (moment.pitch ?? 0) * (1 - 0.6 * now.sprint * moving),
          dip: landingDip(now.landed) * (1 - (now.air?.weight ?? 0)),
          floor: -moment.height * metersPerFoot,
          left: foot('left'),
          right: foot('right'),
        },
      };
    },
  };
}
