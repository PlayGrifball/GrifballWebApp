import { computed, DestroyRef, effect, inject, Injectable, signal, untracked } from '@angular/core';
import { MatchReplayStore } from './matchReplay.store';
import { FeedMedal, MedalSheet, medalsAt, readMedals } from './replayMedals';
import { ReplayPlayback } from './replayPlayback';
import type { CameraMode } from './replayScene';

/** The cameras that are with a player. */
const WITH_ONE: readonly CameraMode[] = ['follow', 'third', 'first', 'helmet', 'visor'];

/** A medal of the feed, its name, and which of the sheet's pictures it is: so many across and down. */
export interface ShownMedal extends FeedMedal { name: string, column: number, row: number }

/** The game's own pictures of its medals: their sheet's address, how it is laid out, and how many rows it has. */
export interface MedalPictures { sheet: MedalSheet, rows: number, url: string }

/** The medals of the player the camera is with, as they earn them. What shows them asks here: over the picture on the page, and in a recorded clip. One per viewer. */
@Injectable()
export class ReplayMedalFeed {
  private readonly playback = inject(ReplayPlayback);
  private readonly store = inject(MatchReplayStore);
  readonly pictures = signal<MedalPictures | null>(null);
  private asked = false;

  /** Whom the camera is with, in a match whose film tells of medals. */
  private readonly watched = computed(() => {
    const follows = this.playback.view() !== '2d' && WITH_ONE.includes(this.playback.camera()) && (this.playback.replay()?.medals.length ?? 0) > 0;
    return follows ? this.playback.selected() : null;
  });

  readonly shown = computed((): ShownMedal[] => {
    const [replay, player, pictures] = [this.playback.replay(), this.watched(), this.pictures()];
    if (!replay || player === null || !pictures) return [];
    const { list, columns } = pictures.sheet;
    return medalsAt(replay, player, this.playback.tick()).flatMap(medal => {
      const own = list[medal.medal];
      return own ? [{ ...medal, name: own.name, column: own.frame % columns, row: Math.floor(own.frame / columns) }] : [];
    });
  });

  constructor() {
    effect(() => {
      if (this.watched() !== null) untracked(() => void this.load());
    });
    inject(DestroyRef).onDestroy(() => {
      const pictures = this.pictures();
      if (pictures) URL.revokeObjectURL(pictures.url);
    });
  }

  /** The pictures, asked for the first time the camera is with someone. */
  private async load(): Promise<void> {
    if (this.asked) return;
    this.asked = true;
    const file = await (await this.store.medals())?.arrayBuffer();
    const read = file ? readMedals(file) : null;
    if (!read) return;
    const { sheet } = read, rows = Math.ceil((Math.max(...sheet.list.map(medal => medal?.frame ?? 0)) + 1) / sheet.columns);
    this.pictures.set({ sheet, rows, url: URL.createObjectURL(read.picture) });
  }
}
