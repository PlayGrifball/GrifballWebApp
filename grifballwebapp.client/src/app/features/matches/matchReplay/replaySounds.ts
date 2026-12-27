import { hash } from './gameBeams';
import { BLAST_AFTER } from './gameHammerBlast';
import { momentsAt, Replay, weaponAt } from './replayFile';
import { firstPersonClassOf } from './replayFirstPerson';
import { toScene } from './replayScene';

/**
 * What the theater sounds like: the game's own recordings, each played when the film says what makes it, from where it is made. The render
 * service has the recordings in one file and says where in it each is (`SoundSheet`); an event has layers that play together, and a layer is
 * one of a few recordings, so that no two swings sound the same. When they play is worked out from the film alone (`cuesOf`), and
 * which recording is the same each time the same moment is watched.
 *
 * EXACT (the game's first-person clips' own sound events): a swing's at its start, a lunge's hum 7 frames of 30 in, a weapon's own sound 10 and 12 frames
 * into drawing it; the blast's with the blast. OURS: how it fades with distance.
 */
export interface SoundSheet {
  /** Where each recording is in the file and how long it lasts, in seconds: by event, layer and variation. */
  events: Record<string, [number, number][][]>;
}

/** A sound to play: when in the film, by whom, and what (an event of the sheet). */
export interface Cue { tick: number, player: number, sound: string }

const FRAME = 1 / 30;
/** What drawing a weapon and swinging it sound like, by its class: each event with the seconds into the action it plays at. */
const DRAWN: Record<string, readonly [string, number][]> = { hammer: [['hammerDraw', 0], ['hammerReady', 10 * FRAME]], sword: [['hammerDraw', 0], ['swordReady', 12 * FRAME]] };
const SWUNG: Record<string, readonly [string, number][]> = { hammer: [['hammerSwing', 0], ['hammerBlast', BLAST_AFTER]], sword: [['swordLunge', 0], ['swordHum', 7 * FRAME]] };

/** Every sound of the match, in the film's order: those whose maker is alive as they play. */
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
  const lives = (cue: Cue) => replay.players.find(p => p.id === cue.player)?.lives.some(l => l.t[0] <= cue.tick && cue.tick <= (l.death ?? l.t[l.t.length - 1])) ?? false;
  return cues.filter(lives).sort((a, b) => a.tick - b.tick);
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
        from.rolloffFactor = FADES;
        [from.positionX.value, from.positionY.value, from.positionZ.value] = place;
        source.connect(from).connect(out);
      } else source.connect(out);
      source.start(0, at, length);
    }
  };

  return {
    /** The film is at `tick` now, playing at `speed` times its own (0: it does not play). `ears` are the camera's, `within` whose eyes it looks through. */
    at(tick: number, speed: number, ears: Ears, within: number | null) {
      const from = last;
      last = tick;
      if (from === null || speed <= 0) return;
      const now = cuesBetween(cues, from, tick, MOST_BETWEEN * replay.tickRate);
      if (now.length === 0) return;
      const { listener } = context;
      [listener.positionX.value, listener.positionY.value, listener.positionZ.value] = ears.position;
      [listener.forwardX.value, listener.forwardY.value, listener.forwardZ.value] = ears.forward;
      [listener.upX.value, listener.upY.value, listener.upZ.value] = ears.up;
      const moments = new Map(momentsAt(replay, tick).map(m => [m.player.id, m]));
      for (const cue of now) {
        const maker = moments.get(cue.player);
        if (maker) play(cue, cue.player === within ? null : toScene(replay, maker.x, maker.y, maker.z, true), speed);
      }
    },
  };
}
