import { Replay } from './replayFile';

/** The mode adds a goal to the score this long after it at most, in seconds (its versions wait 0.3 or 2.1). */
const SCORED_WITHIN = 2.5;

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
