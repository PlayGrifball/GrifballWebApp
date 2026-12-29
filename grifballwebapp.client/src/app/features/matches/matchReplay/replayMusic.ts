import { Replay, scoreAt } from './replayFile';
import { ONE_FROM_WINNING } from './replayAnnouncer';

/**
 * The music of a match's deciding round: the mode's script starts it, one piece and always the same, with the round in which either team can win
 * (its Forge nodes: a round's start with both teams one goal away). It goes on until the match is decided.
 */
export function musicOf(replay: Replay): { from: number, to: number } | null {
  const teams = [...new Set(replay.players.flatMap(p => (p.team === null ? [] : [p.team])))];
  const from = replay.rounds.find(tick => teams.length > 1 && teams.every(team => scoreAt(replay, team, tick) === ONE_FROM_WINNING));
  if (from === undefined) return null;
  return { from, to: replay.scores.find(s => s.tick > from)?.tick ?? replay.end };
}

/** Further than this from where it should be, in seconds, the piece is put there. */
const ASTRAY = 0.3;

/** Has the piece play along with the film: `element` holds it, `seconds` long, and begins again when it is over. */
export function replayMusic(replay: Replay, element: HTMLAudioElement, seconds: number) {
  const music = musicOf(replay);
  element.loop = true;
  return {
    /** The film is at `tick` now, playing at `speed` times its own (0: it does not play). */
    at(tick: number, speed: number) {
      if (!music || speed <= 0 || tick < music.from || tick >= music.to) {
        if (!element.paused) element.pause();
        return;
      }
      const place = (tick - music.from) / replay.tickRate % seconds;
      if (element.playbackRate !== speed) element.playbackRate = speed;
      if (Math.abs(element.currentTime - place) > ASTRAY * Math.max(speed, 1)) element.currentTime = place;
      // (a browser may refuse: it is asked again at the next frame)
      if (element.paused) element.play().catch(() => undefined);
    },
  };
}
