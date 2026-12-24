/**
 * What happened in a replay and when, for its timeline: who died, who scored, and where to jump to see it.
 */
import { hammer, isGrifballs, Replay, ReplayKill, ReplayPlayer } from './replayFile';

/** A line of the kill feed: who killed whom, and with what. */
export interface FeedLine {
  tick: number,
  killer: ReplayPlayer | null,
  victim: ReplayPlayer | null,
  weapon: string | null,
}

/** The film's own names for what a viewer calls something else. */
const called: Partial<Record<string, string>> = { 'Generic Ball': 'Ball' };

/**
 * What a kill was made with, as a viewer calls it. In Grifball only its own weapons are there: a rifle's name is the hammer's
 * (replayFile.ts, isGrifball).
 */
function weaponOf(replay: Replay, kill: ReplayKill): string | null {
  if (!kill.weapon) return null;
  const named = replay.grifball && !isGrifballs(kill.weapon) ? hammer : kill.weapon;
  return called[named] ?? named;
}

/** A kill as the feed words it. */
export function feedLine(replay: Replay, kill: ReplayKill): FeedLine {
  const player = (id: number | undefined) => replay.players.find(p => p.id === id) ?? null;
  const own = kill.suicide === true || kill.killer === undefined || kill.killer === kill.victim;
  return { tick: kill.tick, killer: own ? null : player(kill.killer), victim: player(kill.victim), weapon: weaponOf(replay, kill) };
}

/** Someone died: `team` is theirs, not their killer's. */
export interface DeathEvent extends FeedLine {
  kind: 'death',
  team: number,
  betrayal: boolean,
}

/** A team scored. `tick` is when the ball was brought in: the film's score follows it. */
export interface GoalEvent {
  kind: 'goal',
  tick: number,
  team: number,
  /** Who carried the ball in; null when the film doesn't tell. */
  scorer: ReplayPlayer | null,
  /** Both teams' scores from then on, the first team's first. */
  score: [number, number],
}

export type ReplayEvent = DeathEvent | GoalEvent;

/** Which events the previous and next buttons stop at. */
export type EventChoice = 'goals' | 'all';

/**
 * A goal is counted this soon, at most, after its scorer had the ball last, in seconds. MEASURED in 29 matches: 18 ticks
 * in some and 126 in the others, and the scorers so found are the match's own but for one of 186.
 */
const carriedWithin = 2.5;
/** An event is jumped to this long before it happens, in seconds, to see it come. */
export const leadSeconds = 2;
/** Deaths this close to each other, in seconds, are one fight: one stop for the previous and next buttons. */
const fightSeconds = 2;
/** The next event is at least this far on, and the previous this far back (it plays on while the button is pressed again), in seconds. */
const onwardSeconds = 0.25;
const backSeconds = 1.5;

/** Who had the ball last, of the team, just before it scored, and until when; undefined when the film doesn't tell. */
function broughtIn(replay: Replay, team: number, tick: number) {
  const from = tick - carriedWithin * replay.tickRate;
  return replay.carries.filter(c => c.from <= tick && c.to >= from && replay.players.find(p => p.id === c.player)?.team === team).at(-1);
}

/** Everything the timeline marks, in order: each death of a player on a team, and each time a team's score went up. */
export function eventsOf(replay: Replay): ReplayEvent[] {
  const events: ReplayEvent[] = [];
  for (const kill of replay.kills) {
    const line = feedLine(replay, kill);
    if (line.victim?.team != null) events.push({ kind: 'death', ...line, team: line.victim.team, betrayal: kill.betrayal === true });
  }
  const score: [number, number] = [0, 0];
  for (const { tick, team, score: now } of replay.scores) {
    if (team !== 0 && team !== 1) continue;
    const before = score[team];
    score[team] = now;
    if (now <= before) continue;
    const carry = broughtIn(replay, team, tick);
    events.push({ kind: 'goal', tick: Math.min(tick, carry?.to ?? tick), team, scorer: replay.players.find(p => p.id === carry?.player) ?? null, score: [...score] });
  }
  return events.sort((a, b) => a.tick - b.tick);
}

/** An event in words. */
export function eventText(event: ReplayEvent, teamNames: readonly string[]): string {
  if (event.kind === 'goal') {
    const team = teamNames[event.team];
    const scored = event.scorer ? `${event.scorer.name} scored for ${team}` : `${team} scored`;
    return `${scored}: ${event.score[0]}–${event.score[1]}`;
  }
  const victim = event.victim?.name ?? 'A player';
  const weapon = event.weapon ? ` · ${event.weapon}` : '';
  if (!event.killer) return `${victim} died${weapon}`;
  return `${event.killer.name} ${event.betrayal ? 'betrayed' : 'killed'} ${victim}${weapon}`;
}

/** The tick to jump to for an event: a little before it, never before the match. */
export const beforeEvent = (replay: Replay, event: { tick: number }): number => Math.max(replay.start, event.tick - leadSeconds * replay.tickRate);

/** The events the previous and next buttons stop at: the goals alone, or with them the first death of each fight. */
export function stopsOf(events: readonly ReplayEvent[], choice: EventChoice, tickRate: number): ReplayEvent[] {
  let lastDeath = -Infinity;
  return events.filter(event => {
    if (event.kind === 'goal') return true;
    const opens = event.tick - lastDeath > fightSeconds * tickRate;
    lastDeath = event.tick;
    return choice === 'all' && opens;
  });
}

/** The next stop from a tick (or, `direction` -1, the previous one); undefined when there is none that way. */
export function stopFrom(replay: Replay, stops: readonly ReplayEvent[], tick: number, direction: 1 | -1): ReplayEvent | undefined {
  if (direction === 1) return stops.find(event => beforeEvent(replay, event) > tick + onwardSeconds * replay.tickRate);
  return stops.filter(event => beforeEvent(replay, event) < tick - backSeconds * replay.tickRate).at(-1);
}

/** A mark on the timeline: one goal, or the deaths of one team too close together to tell apart. */
export interface EventMark {
  kind: ReplayEvent['kind'],
  team: number,
  /** Where it starts and ends, in pixels from the timeline's start. */
  from: number,
  to: number,
  events: ReplayEvent[],
}

/** Deaths this many pixels from a mark's first are in the mark: where there are more than fit, the marks' heights tell how many. */
const together = 5;
/** How near the pointer must be to a mark to mean it, in pixels. */
const reachOf = (mark: EventMark) => (mark.kind === 'goal' ? 10 : 4);

/** The marks of a timeline `width` pixels long. */
export function marksOf(replay: Replay, events: readonly ReplayEvent[], width: number): EventMark[] {
  const length = replay.end - replay.start;
  if (width <= 0 || length <= 0) return [];
  const marks: EventMark[] = [];
  const last = new Map<number, EventMark>();
  for (const event of events) {
    const x = Math.min(1, Math.max(0, (event.tick - replay.start) / length)) * width;
    const near = event.kind === 'death' ? last.get(event.team) : undefined;
    if (near && x - near.from < together) {
      near.to = x;
      near.events.push(event);
      continue;
    }
    const mark: EventMark = { kind: event.kind, team: event.team, from: x, to: x, events: [event] };
    marks.push(mark);
    if (event.kind === 'death') last.set(event.team, mark);
  }
  return marks;
}

/**
 * The mark the pointer means: the nearest within reach, a goal before any death. The first team's marks are above the
 * line and the second's below: `lane` (that team) is where the pointer is, and settles it between two as near.
 */
export function markAt(marks: readonly EventMark[], x: number, lane: number): EventMark | null {
  let best: EventMark | null = null;
  let least = Infinity;
  for (const mark of marks) {
    const away = Math.max(mark.from - x, x - mark.to, 0);
    if (away > reachOf(mark)) continue;
    const cost = away + (mark.kind === 'goal' ? 0 : 100) + (mark.team === lane ? 0 : 50);
    if (cost < least) {
      least = cost;
      best = mark;
    }
  }
  return best;
}
