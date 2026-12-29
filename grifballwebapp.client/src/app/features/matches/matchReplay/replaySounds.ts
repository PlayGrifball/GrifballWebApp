import { hash } from './gameBeams';
import { BLAST_AFTER } from './gameHammerBlast';
import { momentsAt, Replay, ReplayCourt, weaponAt } from './replayFile';
import { firstPersonClassOf } from './replayFirstPerson';
import { Announcer, heardLines, linesOf } from './replayAnnouncer';
import { carriersKilled, explosionsOf, goalsOf } from './replayGoals';
import { openGlb } from './replayGlb';
import { flightsOf } from './replayMotion';
import type { Recordings } from './replayRecordings';
import { toScene } from './replayScene';

/**
 * What the theater sounds like: the game's own recordings, each played when the film says what makes it, from where it is made. The render
 * service has the recordings in one file and says where in it each is (`SoundSheet`); an event has layers that play together, and a layer is
 * one of a few recordings, so that no two swings sound the same. When they play is worked out from the film alone (`cuesOf`), and
 * which recording is the same each time the same moment is watched.
 *
 * EXACT (the game's first-person clips' own sound events): a swing's at its start, a lunge's hum 7 frames of 30 in, a weapon's own sound 10 and 12 frames
 * into drawing it; the blast's with the blast; a foot's, a jump's, a landing's and a body's are those the game has for the floor block the courts are
 * built of; a goal's, its explosion's and a dead ball carrier's are what Grifball's own mode script plays (its Forge nodes, the same in every
 * version of the mode the league has played); how loud each layer is, how late, and how it fades with distance are the game's own (`mix`). OURS: how long
 * a body takes to hit the floor, that a thrown goal sounds from who threw it, and how loud all of it is together (replayHearing.ts).
 */
export interface SoundSheet {
  /** Each recording, by its number in the file, and how long it lasts, in seconds: by event, layer and variation. */
  events: Record<string, [number, number][][]>;
  /** How the game plays each of an event's layers, in their order. */
  mix: Record<string, Layer[]>;
}

/** How the game plays a layer. */
export interface Layer {
  /** How much louder than its recording, in decibels. */
  db: number,
  /** How much later than its event, in seconds. */
  late?: number,
  /** How it fades: at how many meters how much of it is left, with straight lines between. Left out: it is as loud anywhere, and from no side. */
  far?: [number, number][],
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
  /** Plays though its maker is dead by now. */
  mode?: boolean,
}

const FRAME = 1 / 30;
/** What drawing a weapon and swinging it sound like, by its class: each event with the seconds into the action it plays at. */
const DRAWN: Record<string, readonly [string, number][]> = { hammer: [['hammerDraw', 0], ['hammerReady', 10 * FRAME]], sword: [['hammerDraw', 0], ['swordReady', 12 * FRAME]] };
const SWUNG: Record<string, readonly [string, number][]> = { hammer: [['hammerSwing', 0], ['hammerBlast', BLAST_AFTER]], sword: [['swordLunge', 0], ['swordHum', 7 * FRAME]] };

/** Slower than this (feet a second) one walks. */
const WALKS_UNDER = 10;
const METERS = 0.3048;

/** What the mode itself plays: each goal and its explosion, and each carrier killed (where the killer stands, for all). */
function modeCues(replay: Replay, court: ReplayCourt | null): Cue[] {
  return [
    ...goalsOf(replay).map(({ tick, player }) => ({ tick, player, sound: 'goalScored', others: 'goalConceded', mode: true })),
    ...explosionsOf(replay, court).map(({ tick, player, at }): Cue => ({ tick, player, sound: 'goalExplosion', place: toScene(replay, at.x, at.y, at.z, true), mode: true })),
    ...carriersKilled(replay).map(({ tick, player }) => ({ tick, player, sound: 'carrierKilled', mode: true })),
  ];
}

/** Every sound of the match that the film tells, in its order: those whose maker is alive as they play, and the mode's own. (The footsteps and the fall of the dead come as they are drawn.) */
export function cuesOf(replay: Replay, court: ReplayCourt | null = null): Cue[] {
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
  return [...cues.filter(lives), ...modeCues(replay, court)].sort((a, b) => a.tick - b.tick);
}

/** Those that play as the film goes from one tick to another: none when it went back, or jumped further than it plays between two frames. */
export function cuesBetween<T extends { tick: number }>(cues: readonly T[], from: number, to: number, most: number): T[] {
  return to <= from || to - from > most ? [] : cues.filter(cue => cue.tick > from && cue.tick <= to);
}

/** Which recording of each of an event's layers plays for a cue (its number in the file), how long (seconds), and the game's own way with the layer. */
export function recordingsOf(sheet: SoundSheet, cue: Pick<Cue, 'tick' | 'player' | 'sound'>): { recording: number, seconds: number, layer: Layer }[] {
  return (sheet.events[cue.sound] ?? []).flatMap((recordings, i) => {
    if (recordings.length === 0) return [];
    const [recording, seconds] = recordings[Math.floor(hash(Math.round(cue.tick), cue.player, i) * recordings.length)];
    return [{ recording, seconds, layer: sheet.mix[cue.sound]?.[i] ?? { db: 0 } }];
  });
}

/** How loud a layer is this many meters away: 1 is its recording as it is. */
export function loudness({ db, far }: Layer, meters: number): number {
  const all = 10 ** (db / 20);
  if (!far?.length) return all;
  const next = far.findIndex(([distance]) => distance > meters);
  if (next <= 0) return all * far.at(next)![1];
  const [[near, more], [away, less]] = [far[next - 1], far[next]];
  return all * (more + (less - more) * (meters - near) / (away - near));
}

/** Where the ears are and which way they face, in the scene's meters. */
export interface Ears { position: readonly [number, number, number], forward: readonly [number, number, number], up: readonly [number, number, number] }

/** The longest the film moves between two frames at which it still sounds, in seconds of the film: a jump is silent. */
const MOST_BETWEEN = 0.5;
/** What plays within so many seconds of the film is unpacked by then, at up to four times its speed. */
const AHEAD = 3;
/** Quieter than this nobody hears it. */
const HEARD = 0.001;

/** What a file of sounds holds: what plays when, every recording one behind the other, where each is (from, bytes), and, when it has any, the music and how many seconds of it. */
export interface SoundFile { sheet: SoundSheet, file: ArrayBuffer, pieces: [number, number][], music: { recording: ArrayBuffer, seconds: number } | null }

/** Where in a GLB's binary chunk a part of it is. */
interface View { byteOffset?: number, byteLength: number }

/** Reads the render service's file: a GLB with no scene, whose first part has the recordings, whose second, if any, is the music, and whose `extras.sounds` is the sheet. Null for anything else. */
export function readSounds(file: ArrayBuffer): SoundFile | null {
  const read = openGlb<{ bufferViews?: View[], extras?: { sounds?: Partial<SoundSheet> & { recordings?: [number, number][], music?: { seconds: number } } } }>(file);
  const { events, mix, recordings, music } = read?.json.extras?.sounds ?? {};
  if (!read || !events || !mix || !recordings || !read.json.bufferViews) return null;
  const [all, piece] = read.json.bufferViews.map(({ byteOffset = 0, byteLength }) => read.binary.slice(byteOffset, byteOffset + byteLength));
  return { sheet: { events, mix }, file: all, pieces: recordings, music: music && piece ? { recording: piece, seconds: music.seconds } : null };
}

/** Where the sounds go: those of the world, and what the announcer says. */
export interface Out { world: AudioNode, voice: AudioNode }

/** Plays a match's sounds in a browser's sound (`context`), from its `recordings` (each asked for a little before it plays), into `out`; `court` says where its goals are. */
export function replaySounds(replay: Replay, sheet: SoundSheet, context: BaseAudioContext, recordings: Pick<Recordings, 'ask' | 'ready'>, out: Out, court: ReplayCourt | null = null) {
  const cues = cuesOf(replay, court);
  const lines = linesOf(replay);
  const announcer = new Announcer();
  let last: number | null = null;
  /** How many steps each player had taken when last looked at. */
  const stepped = new Map<number, number | null>();
  /** Whose body lay on the floor when last looked at. */
  const lay = new Map<number, boolean>();

  const teamOf = (player: number) => replay.players.find(p => p.id === player)?.team;
  /** A cue as whoever is watched hears it: with no one watched, as its maker's team does. */
  const heardBy = (cue: Cue, watched: number | null): Cue => (cue.others !== undefined && watched !== null && teamOf(watched) !== teamOf(cue.player) ? { ...cue, sound: cue.others } : cue);

  /** Plays a recording this loud from `when` on, by the browser's sound's clock; `place` is only the side it comes from. */
  const start = ({ recording, seconds }: { recording: number, seconds: number }, loud: number, rate: number, when: number, place: readonly [number, number, number] | null, to: AudioNode) => {
    const buffer = recordings.ready(recording);
    if (!buffer) return;
    const source = context.createBufferSource();
    source.buffer = buffer;
    source.playbackRate.value = rate;
    const volume = context.createGain();
    volume.gain.value = loud;
    if (place) {
      const from = context.createPanner();
      from.panningModel = 'equalpower';
      from.rolloffFactor = 0;
      [from.positionX.value, from.positionY.value, from.positionZ.value] = place;
      source.connect(from).connect(volume);
    } else source.connect(volume);
    volume.connect(to);
    source.start(when, 0, seconds);
  };
  const play = (cue: Cue, place: readonly [number, number, number] | null, rate: number, ears: Ears) => {
    const meters = place ? Math.hypot(...place.map((v, i) => v - ears.position[i])) : 0;
    for (const recording of recordingsOf(sheet, cue)) {
      const loud = loudness(recording.layer, meters);
      if (loud > HEARD) start(recording, loud, rate, context.currentTime + (recording.layer.late ?? 0) / rate, place, out.world);
    }
  };
  const say = (tick: number, sound: string, rate: number) => {
    for (const recording of recordingsOf(sheet, { tick, player: 0, sound })) {
      const when = announcer.asks(sound, context.currentTime, recording.seconds / rate);
      if (when !== null) start(recording, loudness(recording.layer, 0), rate, when, null, out.voice);
    }
  };

  /** The steps and falls come as they are drawn, not known before: theirs are always asked for. */
  const unforeseen = ['stepWalk', 'stepRun', 'bodyFall'].flatMap(sound => (sheet.events[sound] ?? []).flat().map(([recording]) => recording));
  let beat: number | null = null;
  /** Asks for what plays within the next seconds of the film: twice in each of its seconds is enough. */
  const askAhead = (tick: number) => {
    const now = Math.floor(tick / replay.tickRate * 2);
    if (now === beat) return;
    beat = now;
    const soon = <T extends { tick: number }>(all: readonly T[]) => cuesBetween(all, tick - 1, tick + AHEAD * replay.tickRate, Infinity);
    const heard = [...soon(cues).flatMap(cue => (cue.others === undefined ? [cue] : [cue, { ...cue, sound: cue.others }])), ...soon(lines).map(line => ({ ...line, player: 0 }))];
    for (const recording of unforeseen) recordings.ask(recording);
    for (const cue of heard) for (const { recording } of recordingsOf(sheet, cue)) recordings.ask(recording);
  };

  return {
    /** The film is at `tick` now, playing at `speed` times its own (0: it does not play). `ears` are the camera's, `within` whose eyes it looks through, `watched` whom it is with, `steps` how many steps a player has taken by now (null: they take none), `down` where the body of one who died has come down (null: it has not, or they live). */
    at(tick: number, speed: number, ears: Ears, { within, watched }: { within: number | null, watched: number | null }, steps: (player: number) => number | null, down: (player: number) => readonly [number, number, number] | null) {
      const from = last, moments = new Map(momentsAt(replay, tick).map(m => [m.player.id, m]));
      last = tick;
      askAhead(tick);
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
      for (const line of heardLines(replay, cuesBetween(lines, from, tick, MOST_BETWEEN * replay.tickRate), watched)) say(line.tick, line.sound, speed);
      const now = [...cuesBetween(cues, from, tick, MOST_BETWEEN * replay.tickRate), ...feet, ...fallen];
      if (now.length === 0) return;
      const { listener } = context;
      [listener.positionX.value, listener.positionY.value, listener.positionZ.value] = ears.position;
      [listener.forwardX.value, listener.forwardY.value, listener.forwardZ.value] = ears.forward;
      [listener.upX.value, listener.upY.value, listener.upZ.value] = ears.up;
      for (const made of now) {
        const cue = heardBy(made, watched);
        const maker = moments.get(cue.player);
        if (cue.place) play(cue, cue.place, speed, ears);
        else if (maker) play(cue, cue.player === within ? null : toScene(replay, maker.x, maker.y, maker.z, true), speed, ears);
        // (the mode's sound even when its maker is dead by now, only not from anywhere)
        else if (cue.mode) play(cue, null, speed, ears);
      }
    },
  };
}
