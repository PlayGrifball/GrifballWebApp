import { momentsAt, Replay, ReplayCourt, ReplayKill } from './replayFile';

/** The mode adds a goal to the score this long after it at most, in seconds (its versions wait 0.3 or 2.1). */
const SCORED_WITHIN = 2.5;
/** A carrier's ball is let go of within this many ticks of the kill: any earlier, and they threw it before they died. */
const DROPPED_WITHIN = 2;

/**
 * Every goal: when the ball went in, and who had it last. The film has when the score changed, which the mode does a fixed time after the
 * goal; in the goal it takes the ball from who carries it in, so how long that is shows wherever one was carried in (a thrown one left their hands earlier).
 */
export function goalsOf(replay: Replay): { tick: number, player: number }[] {
  const team = new Map(replay.players.map(p => [p.id, p.team]));
  const had = new Map<number, number>();
  const scored = replay.scores.filter(s => {
    const before = had.get(s.team) ?? 0;
    had.set(s.team, s.score);
    return s.score > before;
  }).map(s => ({ tick: s.tick, carry: replay.carries.filter(c => c.to <= s.tick && team.get(c.player) === s.team).at(-1) }));
  const late = Math.min(...scored.map(s => s.tick - (s.carry?.to ?? -Infinity)));
  return late > SCORED_WITHIN * replay.tickRate ? [] : scored.flatMap(({ tick, carry }) => (carry ? [{ tick: tick - late, player: carry.player }] : []));
}

/** Every goal and where its explosion is, in the film's feet: on the plate of the team that did not score, or where who scored stood when the court's plates are not known. */
export function explosionsOf(replay: Replay, court: ReplayCourt | null): { tick: number, player: number, at: { x: number, y: number, z: number | null } }[] {
  return goalsOf(replay).flatMap(({ tick, player }) => {
    const team = replay.players.find(p => p.id === player)?.team;
    const at = court?.goals.find(g => g.team !== team) ?? momentsAt(replay, tick).find(m => m.player.id === player);
    return at ? [{ tick, player, at: { x: at.x, y: at.y, z: at.z } }] : [];
  });
}

/** Each carrier killed with the ball in hand, by another: when, and by whom. */
export function carriersKilled(replay: Replay): { tick: number, player: number }[] {
  const dropped = ({ tick, victim }: ReplayKill) => replay.carries.some(c => c.player === victim && Math.abs(tick - c.to) <= DROPPED_WITHIN);
  return replay.kills.flatMap(kill => (kill.killer !== undefined && kill.killer !== kill.victim && dropped(kill) ? [{ tick: kill.tick, player: kill.killer }] : []));
}
