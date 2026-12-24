/**
 * What a player's body is doing at each moment of a life, as one thing at a time: the game has one state's clips playing,
 * and goes from one to the next at once (replayPoses.ts smooths what is left of the pose before).
 */
import { Act, thrustSeconds } from './replayAnimation';
import { MotionTrack } from './replayMotion';

/** From this tick on they do this. */
export interface ActFrom { tick: number, act: Act }

/** Faster than the first (m/s) one who stood moves, slower than the second one who moved stands: between, they go on as they were. */
const startsAt = 0.6;
const stopsAt = 0.35;
/** The feet are put right after a stop for this long, in seconds (the game's own clip for it). */
export const settleSeconds = 0.8;
/** What lasts for less than this many ticks is no change: the film's steps make a moment's doubt of one. */
const leastTicks = 6;

/** What a track says of a point of it, when they were doing `was` before it. */
function actAt(track: MotionTrack, i: number, tick: number, was: Act, thrusts: readonly number[], tickRate: number): Act {
  if (thrusts.some(thrust => tick >= thrust && tick < thrust + thrustSeconds * tickRate)) return 'thrust';
  if (track.flights.some(flight => tick >= flight.from && tick < flight.to)) return 'air';
  if (track.thrown[i] > 0.5) return 'thrown';
  if (track.sprint[i] > 0.5) return 'sprint';
  const from = was === 'still' || was === 'settle' ? startsAt : stopsAt;
  return Math.hypot(track.ahead[i], track.left[i]) > from ? 'move' : 'still';
}

/** A life's acts, in order. `thrusts` are the ticks they thrust at. */
export function actsOf(track: MotionTrack, thrusts: readonly number[], tickRate: number): ActFrom[] {
  const acts: ActFrom[] = [];
  for (let i = 0; i < track.x.length; i++) {
    const tick = track.from + i * track.step;
    const act = actAt(track, i, tick, acts.at(-1)?.act ?? 'still', thrusts, tickRate);
    if (act !== acts.at(-1)?.act) acts.push({ tick, act });
  }
  // A moment's doubt goes on as what was before it; then the same thing twice running is one
  const lasts = (from: ActFrom, i: number) => (acts[i + 1]?.tick ?? Infinity) - from.tick >= leastTicks;
  const lasting = acts.filter((from, i) => i === 0 || lasts(from, i) || from.act === 'thrust');
  const told = lasting.filter((from, i) => from.act !== lasting[i - 1]?.act);
  // Who ran and stands settles first
  return told.flatMap((from, i) => {
    const before = told[i - 1]?.act;
    if (from.act !== 'still' || !before) return [from];
    const until = from.tick + settleSeconds * tickRate;
    const settles: ActFrom = { tick: from.tick, act: 'settle' };
    const next = told[i + 1]?.tick ?? Infinity;
    return until < next ? [settles, { tick: until, act: 'still' }] : [settles];
  });
}
