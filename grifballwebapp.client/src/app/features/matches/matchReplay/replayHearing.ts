import { computed, DestroyRef, effect, inject, Injectable, InjectionToken, signal, untracked } from '@angular/core';
import { MatchReplayStore } from './matchReplay.store';
import { ReplayPlayback } from './replayPlayback';
import type { ReplayScene } from './replayScene';
import { Ears, readSounds, replaySounds, SoundSheet } from './replaySounds';

/** The browser's sound, made when it is first wanted. */
export const AUDIO_CONTEXT = new InjectionToken<() => AudioContext>('AUDIO_CONTEXT', { providedIn: 'root', factory: () => () => new AudioContext() });

/** How loud all of it is: the busiest moment of a match, heard through a player's eyes, stays within what a speaker can play. */
const VOLUME = 0.55;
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

  /** The 3D view, while there is one: its camera is where one listens from. */
  readonly scene = signal<Pick<ReplayScene, 'shot' | 'steps' | 'down'> | null>(null);
  private readonly on = computed(() => this.playback.sound() && this.scene() !== null);
  /** The browser's sound once it was wanted: its volume, and what a recorded clip is given of it. */
  private readonly output = signal<{ context: AudioContext, volume: GainNode, heard: MediaStreamAudioDestinationNode } | null>(null);
  private readonly recordings = signal<{ sheet: SoundSheet, buffer: AudioBuffer } | null>(null);
  private loading = false;

  private readonly sounds = computed(() => {
    const [replay, output, recordings] = [this.playback.replay(), this.output(), this.recordings()];
    return replay && output && recordings ? replaySounds(replay, recordings.sheet, output.context, recordings.buffer, output.volume) : null;
  });

  constructor() {
    effect(() => {
      const on = this.on();
      untracked(() => {
        if (on) this.open();
        else ask(this.output()?.context.suspend());
      });
    });
    // A browser lets a page sound only after the visitor did something: a choice kept from an earlier visit waits for them to play
    effect(() => {
      if (this.playback.playing() && this.on()) ask(untracked(this.output)?.context.resume());
    });
    effect(() => {
      const [tick, sounds, scene, on] = [this.playback.tick(), this.sounds(), this.scene(), this.on()];
      if (!on || !sounds || !scene) return;
      untracked(() => {
        const { playing, scanning, speed, camera, selected } = this.playback;
        sounds.at(tick, playing() && scanning() === 0 ? speed() : 0, earsOf(scene.shot()), camera() === 'first' ? selected() : null, player => scene.steps(player), player => scene.down(player));
      });
    });
    inject(DestroyRef).onDestroy(() => {
      ask(this.output()?.context.close());
      this.output.set(null);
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
        output = { context, volume: context.createGain(), heard: context.createMediaStreamDestination() };
      } catch {
        this.playback.say('This browser plays no sound here');
        return;
      }
      output.volume.gain.value = VOLUME;
      output.volume.connect(output.context.destination);
      output.volume.connect(output.heard);
      // Silence, always: with nothing playing the browser gives a recording no sound at all, and all that comes later in it comes too early
      const silence = output.context.createConstantSource();
      silence.offset.value = 0;
      silence.connect(output.heard);
      silence.start();
      this.output.set(output);
    }
    ask(output.context.resume());
    void this.load(output.context);
  }

  private async load(context: AudioContext): Promise<void> {
    if (this.recordings() || this.loading) return;
    this.loading = true;
    try {
      const file = await (await this.store.sounds())?.arrayBuffer();
      const read = file ? readSounds(file) : null;
      if (read) this.recordings.set({ sheet: read.sheet, buffer: await context.decodeAudioData(read.recording) });
      else this.playback.say('The sounds are not here yet');
    } catch {
      this.playback.say('The sounds could not be read');
    } finally {
      this.loading = false;
    }
  }
}
