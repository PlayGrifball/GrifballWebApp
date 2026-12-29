import { computed, DestroyRef, effect, inject, Injectable, InjectionToken, signal, untracked } from '@angular/core';
import { onPhone } from '../../players';
import { MatchReplayStore } from './matchReplay.store';
import { ReplayPlayback } from './replayPlayback';
import type { ReplayCourt } from './replayFile';
import type { ReplayScene } from './replayScene';
import { replayMusic } from './replayMusic';
import { Recordings } from './replayRecordings';
import { Ears, readSounds, replaySounds, SoundSheet } from './replaySounds';

/** The browser's sound, made when it is first wanted. */
export const AUDIO_CONTEXT = new InjectionToken<() => AudioContext>('AUDIO_CONTEXT', { providedIn: 'root', factory: () => () => new AudioContext() });

/** Makes what plays a piece of music, from its address. */
export const AUDIO_ELEMENT = new InjectionToken<(url: string) => HTMLAudioElement>('AUDIO_ELEMENT', { providedIn: 'root', factory: () => url => new Audio(url) });

/** How loud all of it is, OURS as what follows: the announcer comes out about half as loud as a speaker can play. */
const VOLUME = 1.6;
/**
 * A goal's explosion is by the game's own numbers fourteen times as loud as the announcer: the game holds its loudest back, and so does this, from
 * so many decibels below full on. The browser makes up for what that takes, by `MADE_UP` (its own formula), which is taken off again.
 */
const LOUDEST = -9;
const HOLDS = 20;
const MADE_UP = 10 ** (-LOUDEST * (1 - 1 / HOLDS) * 0.6 / 20);
/** A phone keeps the recordings at half as many samples a second. */
const PHONE_RATE = 24000;
/** The camera looks this straight up or down: what is up for its ears is then not the sky. */
const STRAIGHT = 0.99;

/** Asks something of the browser's sound that may come too late: it refuses once the page is left. */
const ask = (asked: Promise<void> | undefined): void => { asked?.catch(() => undefined); };

/** The ears of a camera that stands at `position` and looks at `target`. */
export function earsOf({ position, target }: { position: readonly [number, number, number], target: readonly [number, number, number] }): Ears {
  const [x, y, z] = target.map((v, i) => v - position[i]);
  const long = Math.hypot(x, y, z) || 1;
  return { position, forward: [x / long, y / long, z / long], up: Math.abs(y / long) > STRAIGHT ? [0, 0, -1] : [0, 1, 0] };
}

/**
 * The replay heard: once the visitor turns the sound on, and while there is a 3D view, what happens in the film sounds as the game
 * has it (replaySounds.ts), from where the camera is. Nothing is loaded, and no sound asked of the browser, before that. One per viewer.
 */
@Injectable()
export class ReplayHearing {
  private readonly playback = inject(ReplayPlayback);
  private readonly store = inject(MatchReplayStore);
  private readonly makeContext = inject(AUDIO_CONTEXT);
  private readonly makeElement = inject(AUDIO_ELEMENT);

  /** The 3D view, while there is one: its camera is where one listens from. */
  readonly scene = signal<Pick<ReplayScene, 'shot' | 'steps' | 'down'> | null>(null);
  /** Where the court's goals are, when that is known. */
  readonly court = signal<ReplayCourt | null>(null);
  private readonly on = computed(() => this.playback.sound() && this.scene() !== null);
  /** The browser's sound once it was wanted: where the sounds go, and what a recorded clip is given of it. */
  private readonly output = signal<{ context: AudioContext, out: { world: GainNode, voice: GainNode }, heard: MediaStreamAudioDestinationNode } | null>(null);
  private readonly recordings = signal<{ sheet: SoundSheet, recordings: Recordings } | null>(null);
  /** What plays the music, where it is, and how many seconds of it there are. */
  private readonly piece = signal<{ element: HTMLAudioElement, url: string, seconds: number } | null>(null);
  private loading = false;

  private readonly sounds = computed(() => {
    const [replay, output, recordings] = [this.playback.replay(), this.output(), this.recordings()];
    return replay && output && recordings ? replaySounds(replay, recordings.sheet, output.context, recordings.recordings, output.out, this.court()) : null;
  });

  private readonly music = computed(() => {
    const [replay, piece] = [this.playback.replay(), this.piece()];
    return replay && piece ? replayMusic(replay, piece.element, piece.seconds) : null;
  });

  constructor() {
    effect(() => {
      const on = this.on();
      untracked(() => {
        if (on) this.open();
        else {
          ask(this.output()?.context.suspend());
          this.piece()?.element.pause();
        }
      });
    });
    // A browser lets a page sound only after the visitor did something: a choice kept from an earlier visit waits for them to play
    effect(() => {
      if (this.playback.playing() && this.on()) ask(untracked(this.output)?.context.resume());
    });
    effect(() => {
      const [tick, sounds, scene, on, music] = [this.playback.tick(), this.sounds(), this.scene(), this.on(), this.music()];
      const goes = this.playback.playing() && this.playback.scanning() === 0 ? this.playback.speed() : 0;
      if (!on || !sounds || !scene) return;
      untracked(() => {
        const { camera, selected } = this.playback;
        music?.at(tick, goes);
        sounds.at(tick, goes, earsOf(scene.shot()), { within: camera() === 'first' ? selected() : null, watched: selected() }, player => scene.steps(player), player => scene.down(player));
      });
    });
    inject(DestroyRef).onDestroy(() => {
      ask(this.output()?.context.close());
      this.output.set(null);
      const piece = this.piece();
      piece?.element.pause();
      if (piece) URL.revokeObjectURL(piece.url);
    });
  }

  /** What is heard, for a video of it; null while nothing is. */
  stream(): MediaStream | null {
    return this.on() && this.sounds() ? this.output()?.heard.stream ?? null : null;
  }

  /** Has the browser sound, and the sounds loaded the first time. */
  private open(): void {
    let output = this.output();
    if (!output) {
      try {
        const context = this.makeContext();
        output = { context, out: { world: context.createGain(), voice: context.createGain() }, heard: context.createMediaStreamDestination() };
      } catch {
        this.playback.say('This browser plays no sound here');
        return;
      }
      const { context, out: { world, voice }, heard } = output;
      const held = context.createDynamicsCompressor(), less = context.createGain();
      [held.threshold.value, held.knee.value, held.ratio.value, held.attack.value] = [LOUDEST, 0, HOLDS, 0.001];
      world.connect(held).connect(less);
      less.gain.value = 1 / MADE_UP;
      for (const loud of [world, voice]) loud.gain.value = VOLUME;
      for (const last of [less, voice]) {
        last.connect(context.destination);
        last.connect(heard);
      }
      // Silence, always: with nothing playing the browser gives a recording no sound at all, and all that comes later in it comes too early
      const silence = context.createConstantSource();
      silence.offset.value = 0;
      silence.connect(heard);
      silence.start();
      this.output.set(output);
    }
    ask(output.context.resume());
    void this.load(output);
  }

  private async load({ context, out }: { context: AudioContext, out: { voice: GainNode } }): Promise<void> {
    if (this.recordings() || this.loading) return;
    this.loading = true;
    try {
      const file = await (await this.store.sounds())?.arrayBuffer();
      const read = file ? readSounds(file) : null;
      if (read?.music && !this.piece()) {
        const url = URL.createObjectURL(new Blob([read.music.recording], { type: 'audio/mpeg' })), element = this.makeElement(url);
        context.createMediaElementSource(element).connect(out.voice);
        this.piece.set({ element, url, seconds: read.music.seconds });
      }
      if (read) {
        const unpacks = onPhone() ? new OfflineAudioContext(1, 1, PHONE_RATE) : context;
        this.recordings.set({ sheet: read.sheet, recordings: new Recordings(read.file, read.pieces, piece => unpacks.decodeAudioData(piece)) });
      } else this.playback.say('The sounds are not here yet');
    } catch {
      this.playback.say('The sounds could not be read');
    } finally {
      this.loading = false;
    }
  }
}
