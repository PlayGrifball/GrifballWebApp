import { hash } from './gameBeams';
import { BLAST_AFTER } from './gameHammerBlast';
import { momentsAt, Replay, ReplayKill, weaponAt } from './replayFile';
import { firstPersonClassOf } from './replayFirstPerson';
import { flightsOf } from './replayMotion';
import { toScene } from './replayScene';

/**
 * What the theater sounds like: the game's own recordings, each played when the film says what makes it, from where it is made. The render
 * service has the recordings in one file and says where in it each is (`SoundSheet`); an event has layers that play together, and a layer is
 * one of a few recordings, so that no two swings sound the same. When they play is worked out from the film alone (`cuesOf`), and
 * which recording is the same each time the same moment is watched.
 *
 * EXACT (the game's first-person clips' own sound events): a swing's at its start, a lunge's hum 7 frames of 30 in, a weapon's own sound 10 and 12 frames
 * into drawing it; the blast's with the blast; a foot's, a jump's, a landing's and a body's are those the game has for the floor block the courts are
 * built of; a goal's and a dead ball carrier's are what Grifball's own mode script plays (its Forge nodes, the same in every version of the mode
 * the league has played), and those two are as loud wherever one is. OURS: how the others fade with distance, how long a body takes to hit the floor, and that a thrown goal
 * sounds from who threw it.
 */
export interface SoundSheet {
  /** Where each recording is in the file and how long it lasts, in seconds: by event, layer and variation. */
  events: Record<string, [number, number][][]>;
}

/** A sound to play: when in the film, by whom, and what (an event of the sheet). */
export interface Cue {
  tick: number,
  player: number,
  sound: string,
  /** Where it is made, in the scene's meters, when its maker is no longer there to tell. */
  place?: readonly [number, number, number],
  /** What whoever is not on its maker's team hears instead. */
  others?: string,
  /** As loud wherever one is: only the side it comes from tells where. */
  everywhere?: boolean,
}

const FRAME = 1 / 30;
/** What drawing a weapon and swinging it sound like, by its class: each event with the seconds into the action it plays at. */
const DRAWN: Record<string, readonly [string, number][]> = { hammer: [['hammerDraw', 0], ['hammerReady', 10 * FRAME]], sword: [['hammerDraw', 0], ['swordReady', 12 * FRAME]] };
const SWUNG: Record<string, readonly [string, number][]> = { hammer: [['hammerSwing', 0], ['hammerBlast', BLAST_AFTER]], sword: [['swordLunge', 0], ['swordHum', 7 * FRAME]] };

/** Slower than this (feet a second) one walks. */
const WALKS_UNDER = 10;
const METERS = 0.3048;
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

/** What the mode itself plays: each goal, and each carrier killed with the ball in hand (where the killer stands, for all). */
function modeCues(replay: Replay): Cue[] {
  const dropped = ({ tick, victim }: ReplayKill) => replay.carries.some(c => c.player === victim && Math.abs(tick - c.to) <= DROPPED_WITHIN);
  return [
    ...goalsOf(replay).map(({ tick, player }) => ({ tick, player, sound: 'goalScored', others: 'goalConceded', everywhere: true })),
    ...replay.kills.flatMap(kill => (kill.killer !== undefined && kill.killer !== kill.victim && dropped(kill) ? [{ tick: kill.tick, player: kill.killer, sound: 'carrierKilled', everywhere: true }] : [])),
  ];
}

/** Every sound of the match that the film tells, in its order: those whose maker is alive as they play, and the mode's own. (The footsteps and the fall of the dead come as they are drawn.) */
export function cuesOf(replay: Replay): Cue[] {
  const cues: Cue[] = [];
  const add = (tick: number, player: number, sounds: readonly [string, number][] | undefined) => {
    for (const [sound, late] of sounds ?? []) cues.push({ tick: tick + late * replay.tickRate, player, sound });
  };
  for (const swing of replay.swings) {
    const weapon = weaponAt(replay, swing.player, swing.tick);
    const carried = replay.carries.some(c => c.player === swing.player && c.from <= swing.tick && swing.tick <= c.to);
    add(swing.tick, swing.player, SWUNG[firstPersonClassOf(weapon, carried) ?? '']);
  }
  for (const drawn of replay.weapons) add(drawn.tick, drawn.player, DRAWN[firstPersonClassOf(drawn.weapon, false) ?? '']);
  for (const { tick, player } of replay.jumps) add(tick, player, [['jump', 0]]);
  for (const { tick, player } of replay.thrusts) add(tick, player, [['thrust', 0]]);
  for (const life of replay.players.flatMap(player => player.lives)) {
    const last = life.t.length - 1;
    for (const flight of flightsOf(life, METERS)) if (flight.to <= life.t[last]) add(flight.to, life.player, [['land', 0]]);
  }
  const lives = (cue: Cue) => replay.players.find(p => p.id === cue.player)?.lives.some(l => l.t[0] <= cue.tick && cue.tick <= (l.death ?? l.t[l.t.length - 1])) ?? false;
  return [...cues.filter(lives), ...modeCues(replay)].sort((a, b) => a.tick - b.tick);
}

/** Those that play as the film goes from one tick to another: none when it went back, or jumped further than it plays between two frames. */
export function cuesBetween(cues: readonly Cue[], from: number, to: number, most: number): Cue[] {
  return to <= from || to - from > most ? [] : cues.filter(cue => cue.tick > from && cue.tick <= to);
}

/** Which recording of each of an event's layers plays for a cue. */
export function recordingsOf(sheet: SoundSheet, cue: Cue): [number, number][] {
  return (sheet.events[cue.sound] ?? []).filter(layer => layer.length > 0)
    .map((layer, i) => layer[Math.floor(hash(Math.round(cue.tick), cue.player, i) * layer.length)]);
}

/** Where the ears are and which way they face, in the scene's meters. */
export interface Ears { position: readonly [number, number, number], forward: readonly [number, number, number], up: readonly [number, number, number] }

/** The longest the film moves between two frames at which it still sounds, in seconds of the film: a jump is silent. */
const MOST_BETWEEN = 0.5;
/** Within this many meters a sound is as loud as it gets, and by how much it fades beyond. */
const NEAR = 4;
const FADES = 1.1;

/** What a file of sounds holds: where each is, and the recording they are all in. */
export interface SoundFile { sheet: SoundSheet, recording: ArrayBuffer }

/** 'glTF', and the kinds of a GLB's two chunks: 'JSON' and 'BIN'. */
const GLB = 0x46546c67, JSON_CHUNK = 0x4e4f534a, BINARY_CHUNK = 0x004e4942;

/** Reads the render service's file: a GLB with no scene, whose binary chunk is the recording and whose `extras.sounds` is the sheet. Null for anything else. */
export function readSounds(file: ArrayBuffer): SoundFile | null {
  const view = new DataView(file);
  if (file.byteLength < 28 || view.getUint32(0, true) !== GLB || view.getUint32(16, true) !== JSON_CHUNK) return null;
  const after = 20 + view.getUint32(12, true);
  if (after + 8 > file.byteLength || view.getUint32(after + 4, true) !== BINARY_CHUNK) return null;
  const said = JSON.parse(new TextDecoder().decode(new Uint8Array(file, 20, after - 20))) as { extras?: { sounds?: Partial<SoundSheet> } };
  const events = said.extras?.sounds?.events;
  return events ? { sheet: { events }, recording: file.slice(after + 8, after + 8 + view.getUint32(after, true)) } : null;
}

/** Plays a match's sounds in a browser's sound (`context`), from its `recordings`, into `out`. */
export function replaySounds(replay: Replay, sheet: SoundSheet, context: BaseAudioContext, recordings: AudioBuffer, out: AudioNode) {
  const cues = cuesOf(replay);
  let last: number | null = null;
  /** How many steps each player had taken when last looked at. */
  const stepped = new Map<number, number | null>();
  /** Whose body lay on the floor when last looked at. */
  const lay = new Map<number, boolean>();

  const teamOf = (player: number) => replay.players.find(p => p.id === player)?.team;
  /** A cue as whoever is watched hears it: with no one watched, as its maker's team does. */
  const heardBy = (cue: Cue, within: number | null): Cue => (cue.others !== undefined && within !== null && teamOf(within) !== teamOf(cue.player) ? { ...cue, sound: cue.others } : cue);

  const play = (cue: Cue, place: readonly [number, number, number] | null, rate: number) => {
    for (const [at, length] of recordingsOf(sheet, cue)) {
      const source = context.createBufferSource();
      source.buffer = recordings;
      source.playbackRate.value = rate;
      if (place) {
        const from = context.createPanner();
        from.panningModel = 'equalpower';
        from.distanceModel = 'inverse';
        from.refDistance = NEAR;
        from.rolloffFactor = cue.everywhere ? 0 : FADES;
        [from.positionX.value, from.positionY.value, from.positionZ.value] = place;
        source.connect(from).connect(out);
      } else source.connect(out);
      source.start(0, at, length);
    }
  };

  return {
    /** The film is at `tick` now, playing at `speed` times its own (0: it does not play). `ears` are the camera's, `within` whose eyes it looks through, `steps` how many steps a player has taken by now (null: they take none), `down` where the body of one who died has come down (null: it has not, or they live). */
    at(tick: number, speed: number, ears: Ears, within: number | null, steps: (player: number) => number | null, down: (player: number) => readonly [number, number, number] | null) {
      const from = last, moments = new Map(momentsAt(replay, tick).map(m => [m.player.id, m]));
      last = tick;
      const feet = [...moments].flatMap(([player, moment]): Cue[] => {
        const [before, now] = [stepped.get(player) ?? null, steps(player)];
        stepped.set(player, now);
        // (more at once is no walk: other clips, or another life)
        return before !== null && now !== null && now > before && now - before <= 2 ? [{ tick, player, sound: moment.speed < WALKS_UNDER ? 'stepWalk' : 'stepRun' }] : [];
      });
      const fallen = replay.players.flatMap(({ id }): Cue[] => {
        const place = down(id), fell = place && lay.get(id) === false;
        lay.set(id, place !== null);
        return fell ? [{ tick, player: id, sound: 'bodyFall', place }] : [];
      });
      if (from === null || speed <= 0 || tick <= from || tick - from > MOST_BETWEEN * replay.tickRate) return;
      const now = [...cuesBetween(cues, from, tick, MOST_BETWEEN * replay.tickRate), ...feet, ...fallen];
      if (now.length === 0) return;
      const { listener } = context;
      [listener.positionX.value, listener.positionY.value, listener.positionZ.value] = ears.position;
      [listener.forwardX.value, listener.forwardY.value, listener.forwardZ.value] = ears.forward;
      [listener.upX.value, listener.upY.value, listener.upZ.value] = ears.up;
      for (const made of now) {
        const cue = heardBy(made, within);
        const maker = moments.get(cue.player);
        if (cue.place) play(cue, cue.place, speed);
        else if (maker) play(cue, cue.player === within ? null : toScene(replay, maker.x, maker.y, maker.z, true), speed);
        // (the mode's sound even when its maker is dead by now, only not from anywhere)
        else if (cue.everywhere) play(cue, null, speed);
      }
    },
  };
}
