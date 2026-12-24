/**
 * Who lies dead at a moment, and how the blow threw them. The film keeps a dead player's body until the tick they come
 * back, but tells nothing of where it goes: the game lets it fall by itself, and so does the theater (replayRagdoll.ts).
 */
import { hash } from './gameBeams';
import { Replay, ReplayKill, ReplayLife, ReplayPlayer } from './replayFile';

/** A death whose body lies on the court. */
export interface Death {
  player: ReplayPlayer,
  life: ReplayLife,
  /** The tick they died on, and the one their body is gone from. */
  tick: number,
  until: number,
  kill: ReplayKill | null,
}

/** How long a body lies when the film has no next life to end it, in seconds: the time to respawn in Grifball's films. */
const liesSeconds = 4.05;
/** A next life later than this many times that is another round's: the body does not lie till then. */
const liesMost = 2;

/** The body of a player at a tick: that of their last life, from its death until they live again. Null when they live, or before they ever did. */
export function deathAt(replay: Replay, player: ReplayPlayer, tick: number): Death | null {
  let index = -1;
  for (let i = 0; i < player.lives.length && player.lives[i].t[0] <= tick; i++) index = i;
  const life = player.lives[index];
  if (life?.death === undefined || tick <= life.t[life.t.length - 1]) return null;
  const died = life.death;
  const lies = liesSeconds * replay.tickRate;
  const next = player.lives[index + 1]?.t[0] ?? Infinity;
  const until = next - died <= lies * liesMost ? next : died + lies;
  if (tick >= until) return null;
  return { player, life, tick: died, until, kill: replay.kills.find(k => k.victim === player.id && Math.abs(k.tick - died) <= 3) ?? null };
}

/** What a blow gives a body, in meters a second along the scene's axes (x and z the ground, y up), and its turning over (radians a second about each). */
export interface Blow { push: [number, number, number], spin: [number, number, number] }

/**
 * A hammer's blast, in meters a second: MEASURED in a film, whose players tell their speed on the tick they die,
 * the blast in it already. 137 deaths by it: thrown straight away from the hammer (5 degrees off, by the median),
 * faster the nearer they stood: 14.6 from 3.5 m, 12.9 from 6.5 m, 11.4 from 8.5 m, whichever way they ran.
 */
const blastNear = 16.6;
const blastLess = 0.6;
/** What the body rises by besides. INFERRED: on the floor the film's speeds are level, and the falling body itself is never in the film. */
const blastRise = 3.4;
/** A blow by hand, whose push the film does not tell (the speed is the one before it). INFERRED, by the look of the game: a hammer's that hits throws, a sword's and the ball's fell. */
const blows: Record<'hammer' | 'sword' | 'other', { push: number, rise: number }> = {
  hammer: { push: 9, rise: 3 },
  sword: { push: 3.4, rise: 1.4 },
  other: { push: 3, rise: 1.1 },
};

/** Which way (along the scene's x and z) a killer's blow goes to a player who died, and how far apart they stood in meters; null when nobody did it. */
export function wayOf(replay: Replay, { kill, life, tick, player }: Death, metersPerFoot: number): { x: number, z: number, apart: number } | null {
  const by = kill?.killer === undefined || kill.killer === player.id ? undefined : replay.players.find(p => p.id === kill.killer);
  const from = by?.lives.find(l => l.t[0] <= tick && tick - l.t[l.t.length - 1] <= 4);
  if (!from) return null;
  let at = from.t.length - 1;
  while (at > 0 && from.t[at] > tick) at--;
  const next = Math.min(at + 1, from.t.length - 1);
  const part = next > at ? (tick - from.t[at]) / (from.t[next] - from.t[at]) : 0;
  const stood = (column: Float64Array) => column[at] + (column[next] - column[at]) * part;
  const last = life.t.length - 1;
  const [east, north] = [(life.x[last] - stood(from.x)) * metersPerFoot, (life.y[last] - stood(from.y)) * metersPerFoot];
  const apart = Math.hypot(east, north);
  // On the very same spot: the way the killer looks
  const yaw = from.yaw?.[at] ?? 0;
  return apart > 0.05 ? { x: east / apart, z: -north / apart, apart } : { x: Math.cos(yaw), z: -Math.sin(yaw), apart };
}

/** The weapon that struck a player down and which way (along the scene's x and z); null for any other death: the film says of each what it was, and a hammer's blast ("world") is no direct hit. */
export function struckFrom(replay: Replay, death: Death, metersPerFoot: number): { weapon: 'hammer' | 'other', way: [number, number] } | null {
  const { kill } = death;
  if (!kill || kill.cause === 'world') return null;
  const way = wayOf(replay, death, metersPerFoot);
  return way && { weapon: kill.weapon?.toLowerCase().includes('hammer') ? 'hammer' : 'other', way: [way.x, way.z] };
}

/** How a death throws the body: away from its killer, by what killed it; the same every time for the same death. Nothing but the way they went when nobody did it. For who has no ragdoll of the game's (replayDying.ts). */
export function blowOf(replay: Replay, death: Death, metersPerFoot: number): Blow {
  const { kill, tick, player } = death;
  const found = wayOf(replay, death, metersPerFoot);
  if (!found) return { push: [0, 0, 0], spin: [0, 0, 0] };
  const { x, z, apart } = found;
  const blast = kill!.cause === 'world';
  const name = kill!.weapon?.toLowerCase() ?? '';
  const blow = blows[(['hammer', 'sword'] as const).find(weapon => name.includes(weapon)) ?? 'other'];
  const push = blast ? Math.max(8, blastNear - blastLess * apart) : blow.push;
  // Each death turns its own way: over backward or forward from the blow, and a little about the upright
  const [over, about, up] = [hash(tick, player.id, 1), hash(tick, player.id, 2), hash(tick, player.id, 3)];
  const rise = (blast ? blastRise : blow.rise) * (0.8 + 0.5 * up);
  const tumble = push * (0.28 + 0.3 * over);
  return { push: [x * push, rise, z * push], spin: [z * tumble, (about - 0.5) * push * 0.5, -x * tumble] };
}
