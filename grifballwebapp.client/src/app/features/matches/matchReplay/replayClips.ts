import { DOCUMENT } from '@angular/common';
import { computed, DestroyRef, effect, inject, Injectable, signal, untracked } from '@angular/core';
import { ClipPoint, shotAt, withPoint } from './replayClipPath';
import { clock } from './replayFile';
import { ReplayHearing } from './replayHearing';
import { ReplayPlayback } from './replayPlayback';
import { ReplayClipCanvas } from './replayClipCanvas';
import { CANVAS_RECORDER, endingOf, FILE_SAVER, Recording } from './replayRecorder';
import type { ReplayScene } from './replayScene';

/** What a clip is made of: the scene whose camera it moves, and the canvas it is drawn on. */
export interface ClipStage { readonly scene: Pick<ReplayScene, 'shot' | 'film' | 'drawUnseen' | 'onDrawn'>, readonly canvas: HTMLCanvasElement }

/** The longest a clip is recorded, in milliseconds: it is kept in the browser's memory until it is saved. */
export const longestClip = 180_000;

/**
 * Clips of the replay: places for the camera, each at a moment of the film, a glide through them, and a video of it (or of
 * what is watched, without any) that the browser records and saves. Nothing leaves the visitor's machine. One per viewer.
 */
@Injectable()
export class ReplayClips {
  private readonly playback = inject(ReplayPlayback);
  private readonly hearing = inject(ReplayHearing);
  private readonly recorder = inject(CANVAS_RECORDER);
  private readonly picture = inject(ReplayClipCanvas);
  private readonly save = inject(FILE_SAVER);

  /** The 3D view, while there is one. */
  readonly stage = signal<ClipStage | null>(null);
  /** The camera's places, in the film's order. */
  readonly points = signal<readonly ClipPoint[]>([]);
  readonly doing = signal<'nothing' | 'showing' | 'recording'>('nothing');
  /** Whether this browser can record a video. */
  readonly able = this.recorder.able;
  /** Whether there is a way for the camera to go. */
  readonly path = computed(() => this.points().length >= 2);
  /** The points as they are listed: each with its moment. */
  readonly listed = computed(() => {
    const replay = this.playback.replay();
    return this.points().map(point => ({ point, at: replay ? clock(replay, point.tick) : '' }));
  });
  private recording: Recording | null = null;
  private longest: ReturnType<typeof setTimeout> | undefined;
  /** Whether the camera is on its way through the points. */
  private gliding = false;
  /** The moment the clip set out from: its file's name. */
  private from = 0;

  constructor() {
    // The page was left: what was recorded so far is saved
    const [destroyRef, document] = [inject(DestroyRef), inject(DOCUMENT)];
    destroyRef.onDestroy(() => void this.stop());
    // Nothing is drawn in a hidden tab: a clip would stand still
    const onHidden = () => { if (document.hidden) void this.stop(); };
    document.addEventListener('visibilitychange', onHidden);
    destroyRef.onDestroy(() => document.removeEventListener('visibilitychange', onHidden));
    // Another match, or none: its points are of no use
    effect(() => {
      this.playback.replay();
      untracked(() => {
        void this.stop();
        this.points.set([]);
      });
    });
    // The view was turned from: what was recorded so far is saved
    effect(() => {
      if (this.stage() === null) untracked(() => void this.stop());
    });
    // The camera where it is to be at this moment. At the last point, or when the visitor pauses or takes another camera, it is over
    effect(() => {
      const [tick, playing, stage] = [this.playback.tick(), this.playback.playing(), this.stage()], held = this.playback.camera() === 'free';
      if (this.doing() === 'nothing' || !stage) return;
      untracked(() => {
        if (this.gliding && held) stage.scene.film(shotAt(this.points(), tick));
        if (!playing || (this.gliding && (!held || tick >= (this.points().at(-1)?.tick ?? 0)))) void this.stop();
      });
    });
  }

  /** The camera as it is now, at this moment of the film. */
  add(): void {
    const stage = this.stage();
    if (!stage) return;
    this.points.update(points => withPoint(points, { tick: Math.round(this.playback.tick()), shot: stage.scene.shot() }));
    this.playback.say(`Camera point ${this.points().length === 1 ? 'set. Go to another moment and set the next' : 'set'}`);
  }

  remove(point: ClipPoint): void {
    this.points.update(points => points.filter(other => other !== point));
  }

  clear(): void {
    this.points.set([]);
  }

  /** To a point: its moment, and the free camera standing where it was. */
  goTo(point: ClipPoint): void {
    const stage = this.stage();
    if (!stage) return;
    this.playback.playing.set(false);
    this.playback.tick.set(point.tick);
    stage.scene.film(point.shot);
    stage.scene.film(null);
    this.takeCamera();
  }

  /** Plays the camera's way through the points, at the speed that is picked. */
  show(): void {
    if (this.path()) this.begin('showing');
  }

  /** Records a video: the camera's way through the points, or from here on what is watched, until it is stopped. */
  record(): void {
    const stage = this.stage();
    if (!stage || !this.able || this.doing() === 'recording') return;
    if (!this.begin('recording')) return;
    try {
      // One before this may tell of its end only now
      const canvas = this.playback.clipHud() ? this.picture.begin(stage) : stage.canvas;
      const started = this.recorder.start(canvas, () => { if (this.recording === started) void this.stop(); }, this.hearing.stream());
      this.recording = started;
      stage.scene.drawUnseen(true);
    } catch {
      this.playback.say('This browser could not record the video');
      void this.stop();
      return;
    }
    this.longest = setTimeout(() => void this.stop('Video saved: three minutes is the longest'), longestClip);
  }

  /** Plays the camera's way, or stops it. */
  toggleShow(): void {
    if (this.doing() === 'showing') void this.stop();
    else this.show();
  }

  /** Records, or stops and saves what was. */
  toggleRecord(): void {
    if (this.doing() === 'recording') void this.stop();
    else this.record();
  }

  /** Has the free camera, without the visitor's mouse with it. */
  private takeCamera(): void {
    if (this.playback.camera() === 'free') return;
    this.playback.takenByClip = true;
    this.playback.camera.set('free');
  }

  /** Stops, and saves what was recorded. */
  async stop(saved = 'Video saved'): Promise<void> {
    if (this.doing() === 'nothing') return;
    const [recording, stage, replay] = [this.recording, this.stage(), this.playback.replay()];
    this.recording = null;
    clearTimeout(this.longest);
    this.doing.set('nothing');
    this.playback.playing.set(false);
    if (this.gliding) stage?.scene.film(null);
    this.gliding = false;
    if (!recording) {
      this.picture.end();
      return;
    }
    stage?.scene.drawUnseen(false);
    const video = await recording.stop();
    this.picture.end();
    if (video.size === 0) {
      this.playback.say('Nothing was recorded');
      return;
    }
    this.save(video, `grifball ${replay ? clock(replay, this.from).replace(':', '-') : 'clip'}.${endingOf(video.type)}`);
    this.playback.say(saved);
  }

  /** Starts the film, and the camera's glide where there is one; false at the film's end, with nothing to come. */
  private begin(what: 'showing' | 'recording'): boolean {
    void this.stop();
    const first = this.points().at(0);
    this.gliding = this.path();
    if (this.gliding && first) {
      this.playback.tick.set(first.tick);
      this.takeCamera();
      this.stage()?.scene.film(first.shot);
    } else if (this.playback.atEnd()) {
      this.playback.say('The match is over here: go back to where the clip starts');
      return false;
    }
    this.from = this.playback.tick();
    this.doing.set(what);
    this.playback.playing.set(true);
    return true;
  }
}
