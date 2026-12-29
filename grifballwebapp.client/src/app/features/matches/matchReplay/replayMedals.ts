import { Replay } from './replayFile';
import { openGlb } from './replayGlb';

/**
 * The medals on the screen, as the game's HUD has them: its medal feed's layout and animation (cusc -1008412557, medal_and_score_combo_feed, and
 * -1981413557, _medal_item) and its times (uihg 14718). EXACT: the feed's place and sizes on a screen of 3840 by 2160, how each part moves, how long a medal
 * stays, how many there are at most. INFERRED: that the first half of the animation is a medal's coming and the second its going, that the newest
 * is on top (it comes from above and moves the others down), that names are in capitals, and how a part's motion eases. Left out: the points
 * beside them, and the lines round a legendary or mythic one.
 */
export interface MedalSheet {
  /** A picture's side in the sheet, in pixels, and how many are side by side. */
  size: number,
  columns: number,
  /** Each medal of the game's own list: its name and which of the pictures it is; null for one without. */
  list: ({ name: string, frame: number } | null)[],
}

/** What a file of medals holds: where each is, and the picture they are all in. */
export interface MedalFile { sheet: MedalSheet, picture: Blob }

/** How a medal is on the screen now: its place in units of a screen 2160 high, how much of it is there, and how big it is of its size. */
export interface MedalPose {
  /** How far its line is under the feed's first. */
  down: number,
  /** How far its picture is from its line. */
  drop: number,
  icon: { opacity: number, scale: number },
  name: { opacity: number, scale: number },
  /** The light that runs along its name: from its left (0) or to its right (1), and how much of it. */
  shine: { from: 0 | 1, width: number, opacity: number },
}

/** A medal of the feed. */
export interface FeedMedal { key: string, medal: number, pose: MedalPose }

/** How long a medal stays, how long it takes to come and when it begins to go, in seconds. */
const STAYS = 2.5, COMES = 0.25, GOES = 1.5;
/** The most at once. */
const MOST = 5;
/** A line's height with the gap to the next, how far above its own place one begins, and how long it takes to get there. */
const LINE = 89, ABOVE = 80, SETTLES = 0.167;

type Keys = readonly (readonly [number, number])[];
/** The animation's own keys: the second of it (it lasts one), and the value there. */
const ICON_SCALE: Keys = [[0, 1.7], [0.267, 1.3]];
const ICON_DROP: Keys = [[0, -300], [0.067, -300], [0.267, 0]];
const ICON_OPACITY: Keys = [[0, 0], [0.067, 1], [0.633, 1], [0.667, 0.4], [0.7, 0.8], [0.733, 0.2], [0.767, 0.6], [0.8, 0.2], [0.833, 0.6], [1, 0]];
const NAME_SCALE: Keys = [[0, 1.3], [0.1, 1]];
const NAME_OPACITY: Keys = [[0, 1], [0.533, 1], [0.567, 0.4], [0.6, 0.8], [0.633, 0.2], [0.667, 0.6], [0.7, 0.2], [0.733, 0.6], [0.933, 0]];
const SHINE_WIDTH: Keys = [[0, 0], [0.133, 1], [0.267, 0]];
const SHINE_OPACITY: Keys = [[0, 0.3], [0.133, 0.6], [0.267, 0.3]];
/** Up to here a part's motion slows down toward each key; the flicker after it is straight. */
const EASED = 0.5;

const slowing = (part: number): number => 1 - (1 - part) ** 3;

/** The value of a part at a moment of the animation. */
function valueAt(keys: Keys, at: number): number {
  const next = keys.findIndex(([when]) => when > at);
  if (next === 0) return keys[0][1];
  if (next < 0) return keys.at(-1)![1];
  const [[from, before], [to, after]] = [keys[next - 1], keys[next]], part = (at - from) / (to - from);
  return before + (after - before) * (to > EASED ? part : slowing(part));
}

/** Which moment of the animation a medal this old is at. */
function momentOf(age: number): number {
  if (age < COMES) return age / COMES / 2;
  return age < GOES ? 0.5 : 0.5 + (age - GOES) / (STAYS - GOES) / 2;
}

/** The medals the player has on the screen at a tick, the newest first. */
export function medalsAt(replay: Replay, player: number, tick: number): FeedMedal[] {
  const ageOf = (then: number) => (tick - then) / replay.tickRate;
  const mine = replay.medals.filter(m => m.player === player && m.tick <= tick && ageOf(m.tick) < STAYS).reverse().slice(0, MOST);
  const settled = mine.map(m => slowing(Math.min(ageOf(m.tick) / SETTLES, 1)));
  return mine.map(({ tick: then, medal }, i) => {
    const at = momentOf(ageOf(then)), newer = settled.slice(0, i).reduce((sum, part) => sum + part, 0);
    return {
      key: `${then}-${medal}`, medal,
      pose: {
        down: newer * LINE - (1 - settled[i]) * ABOVE, drop: valueAt(ICON_DROP, at),
        icon: { opacity: valueAt(ICON_OPACITY, at), scale: valueAt(ICON_SCALE, at) }, name: { opacity: valueAt(NAME_OPACITY, at), scale: valueAt(NAME_SCALE, at) },
        shine: { from: at < 0.133 ? 0 : 1, width: valueAt(SHINE_WIDTH, at), opacity: valueAt(SHINE_OPACITY, at) },
      },
    };
  });
}

/** Reads the render service's file: a GLB with no scene, whose binary chunk is the picture and whose `extras.medals` is the sheet. Null for anything else. */
export function readMedals(file: ArrayBuffer): MedalFile | null {
  const read = openGlb<{ extras?: { medals?: MedalSheet }, images?: { mimeType?: string }[] }>(file);
  const sheet = read?.json.extras?.medals;
  return read && sheet ? { sheet, picture: new Blob([read.binary], { type: read.json.images?.[0]?.mimeType ?? 'image/webp' }) } : null;
}
