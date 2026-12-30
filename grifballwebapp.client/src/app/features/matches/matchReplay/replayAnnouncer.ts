import { ballSpeedAt } from './replayBall';
import { Replay, scoreAt } from './replayFile';
import { carriersKilled, goalsOf } from './replayGoals';

/**
 * What the announcer says of a match and to whom. EXACT: the lines, what each is said of and who hears it are Grifball's own mode script's (its
 * Forge nodes, the same in every version of the mode the league has played), and a medal's line is the game's for that medal. INFERRED, as the
 * film does not say it: that a ball that is back without a goal was reset; and in the file of an older decoder, which has no flight of the ball, that
 * one let go of by someone alive was thrown. Left out: what is said in the map's intro, which is over when a replay starts.
 */
export interface Line {
  tick: number,
  /** An event of the sheet of sounds. */
  sound: string,
  /** Who hears it: everyone, one team, or one player. */
  to: 'all' | { team: number } | { player: number },
}

/** The script looks how fast a ball let go of flies this many seconds after: faster than this, in feet a second, it was thrown. */
const LOOKS_AFTER = 0.2;
const THROWN = 50;
/** A ball struck out of the air with a hammer while it flew faster than that is a rejection, said this many seconds after. */
const REJECTION_AFTER = 0.3;
/** So near in ticks, a goal and the end of the carry that made it are the same moment. */
const SAME = 5;
/** One goal more wins a match of rounds: the script has it for the league's nine rounds at most. */
export const ONE_FROM_WINNING = 4;

const teamsOf = (replay: Replay): number[] => [...new Set(replay.players.flatMap(p => (p.team === null ? [] : [p.team])))];

/** What is said of the ball: who has it now, and that it was let go of or put back. */
function ballLines(replay: Replay, teamOf: (player: number) => number | null, goals: ReturnType<typeof goalsOf>): Line[] {
  const teams = teamsOf(replay);
  const lines: Line[] = [];
  for (const { player, from, to } of replay.carries) {
    const mine = teamOf(player);
    if (mine === null || from < replay.start) continue;
    lines.push(...teams.map((team): Line => ({ tick: from, sound: team === mine ? 'sayWeHaveBall' : 'sayBallTaken', to: { team } })));
    // (in a goal the mode takes the ball from its carrier, and at the end of the film nobody let go of it)
    if (to >= replay.end || goals.some(goal => goal.player === player && Math.abs(goal.tick - to) <= SAME)) continue;
    const looks = to + LOOKS_AFTER * replay.tickRate, loose = replay.loose.find(l => l.from >= to && l.from <= looks), speed = loose ? ballSpeedAt(loose, looks) : null;
    const died = replay.kills.some(kill => kill.victim === player && Math.abs(kill.tick - to) <= 2);
    const thrown = speed === null ? !died : speed * replay.tickRate > THROWN;
    lines.push({ tick: looks, sound: thrown ? 'sayBallThrown' : 'sayBallDropped', to: 'all' });
  }
  replay.loose.slice(1).forEach(({ from }, i) => {
    const lay = replay.loose[i].from;
    const since = (tick: number) => tick > lay && tick <= from;
    if (lay >= replay.start && ![...replay.carries.map(c => c.from), ...replay.scores.map(s => s.tick), ...replay.rounds].some(since)) lines.push({ tick: from, sound: 'sayBallReset', to: 'all' });
  });
  return lines;
}

/** What is said of the score: a goal, that the ball comes back after it, and at the start of a round that it may be the last. */
function scoreLines(replay: Replay, teamOf: (player: number) => number | null, goals: ReturnType<typeof goalsOf>): Line[] {
  const teams = teamsOf(replay);
  const lines = goals.flatMap(({ tick, player }) => teams.map((team): Line => ({ tick, sound: team === teamOf(player) ? 'sayGoal' : 'sayEnemyScored', to: { team } })));
  // A match without rounds goes on after a goal, with a new ball
  if (replay.rounds.length === 0)
    lines.push(...replay.scores.filter(s => goals.some(goal => goal.tick <= s.tick) && replay.loose.some(l => l.from > s.tick)).map(({ tick }): Line => ({ tick, sound: 'sayBallIncoming', to: 'all' })));
  for (const tick of replay.rounds) {
    const near = teams.filter(team => scoreAt(replay, team, tick) === ONE_FROM_WINNING);
    if (near.length > 1) lines.push({ tick, sound: 'sayNextPoint', to: 'all' });
    else if (near.length === 1) lines.push(...teams.map((team): Line => ({ tick, sound: near.includes(team) ? 'sayNearing' : 'sayEnemyNearing', to: { team } })));
  }
  return lines;
}

/** Everything the announcer says in the match, in its order. */
export function linesOf(replay: Replay): Line[] {
  const teamOf = (player: number) => replay.players.find(p => p.id === player)?.team ?? null;
  const goals = goalsOf(replay);
  return [
    ...scoreLines(replay, teamOf, goals), ...ballLines(replay, teamOf, goals),
    ...replay.strikes.filter(({ speed }) => speed > THROWN).map(({ tick }): Line => ({ tick: tick + REJECTION_AFTER * replay.tickRate, sound: 'sayRejection', to: 'all' })),
    ...carriersKilled(replay).map(({ tick, player }): Line => ({ tick, sound: 'sayCarrierKill', to: { player } })),
    ...replay.medals.map(({ tick, player, medal }): Line => ({ tick, sound: `medal${medal}`, to: { player } })),
  ].sort((a, b) => a.tick - b.tick);
}

/** The lines the watched player hears. With no one watched: what a goal's own team hears and nothing of the other's, and everyone's medals. */
export function heardLines(replay: Replay, lines: readonly Line[], watched: number | null): Line[] {
  const team = replay.players.find(p => p.id === watched)?.team ?? null;
  if (watched === null) return lines.filter(({ sound }) => !['sayEnemyScored', 'sayBallTaken', 'sayEnemyNearing'].includes(sound));
  return lines.filter(({ to }) => to === 'all' || ('team' in to ? to.team === team : to.player === watched));
}

/** A line that would have to wait longer than this for those before it is not said any more, in seconds (OURS), but for what a match is about: its goals, and that it is nearly won. */
const WAITS = 2.5;
const ALWAYS: readonly string[] = ['sayGoal', 'sayEnemyScored', 'sayNearing', 'sayEnemyNearing', 'sayNextPoint'];

/** One announcer: he says one line at a time, the next when he is done. */
export class Announcer {
  /** When he is done with what he says, by the browser's sound's clock. */
  private busyUntil = 0;

  /** When a line (`sound`) that lasts `seconds` is said if it is asked for `now`: null when he would come to it too late. */
  asks(sound: string, now: number, seconds: number): number | null {
    const from = Math.max(now, this.busyUntil);
    if (from - now > WAITS && !ALWAYS.includes(sound)) return null;
    this.busyUntil = from + seconds;
    return from;
  }
}
