import { ChangeDetectionStrategy, Component, computed, DestroyRef, effect, inject, signal, untracked } from '@angular/core';
import { MatchReplayStore } from './matchReplay.store';
import { MedalSheet, medalsAt, readMedals } from './replayMedals';
import { ReplayPlayback } from './replayPlayback';
import type { CameraMode } from './replayScene';

/** The cameras that are with a player. */
const WITH_ONE: readonly CameraMode[] = ['follow', 'third', 'first', 'helmet', 'visor'];

/** The medals of the player the camera is with, over the picture as they earn them: the game's own pictures, where its HUD has them. */
@Component({
  selector: 'app-replay-medals',
  template: `
    @for (medal of shown(); track medal.key) {
      <div class="rm-line" [style.--down]="medal.pose.down">
        <span class="rm-name" [style.opacity]="medal.pose.name.opacity">
          <span class="rm-name__text" [style.scale]="medal.pose.name.scale">{{medal.name}}</span>
          <span class="rm-shine" [style.opacity]="medal.pose.shine.opacity" [style.transform-origin]="medal.pose.shine.from === 0 ? 'left' : 'right'" [style.scale]="medal.pose.shine.width + ' 1'"></span>
        </span>
        <span class="rm-icon" [style.--drop]="medal.pose.drop" [style.opacity]="medal.pose.icon.opacity" [style.scale]="medal.pose.icon.scale"
          [style.background-image]="medal.image" [style.background-size]="medal.sheet" [style.background-position]="medal.place"></span>
      </div>
    }`,
  styleUrl: './replayMedals.component.scss',
  host: { 'aria-hidden': 'true' },
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class ReplayMedalsComponent {
  private readonly playback = inject(ReplayPlayback);
  private readonly store = inject(MatchReplayStore);
  private readonly pictures = signal<{ sheet: MedalSheet, url: string } | null>(null);
  private asked = false;

  /** Whom the camera is with, in a match whose film tells of medals. */
  private readonly watched = computed(() => {
    const follows = this.playback.view() !== '2d' && WITH_ONE.includes(this.playback.camera()) && (this.playback.replay()?.medals.length ?? 0) > 0;
    return follows ? this.playback.selected() : null;
  });

  protected readonly shown = computed(() => {
    const [replay, player, pictures] = [this.playback.replay(), this.watched(), this.pictures()];
    if (!replay || player === null || !pictures) return [];
    const { sheet: { list, columns }, url } = pictures, rows = Math.ceil((Math.max(...list.map(m => m?.frame ?? 0)) + 1) / columns);
    return medalsAt(replay, player, this.playback.tick()).flatMap(({ key, medal, pose }) => {
      const own = list[medal];
      if (!own) return [];
      const place = `${(own.frame % columns) / (columns - 1) * 100}% ${Math.floor(own.frame / columns) / Math.max(rows - 1, 1) * 100}%`;
      return [{ key, pose, name: own.name, image: `url("${url}")`, sheet: `${columns * 100}% ${rows * 100}%`, place }];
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
    if (read) this.pictures.set({ sheet: read.sheet, url: URL.createObjectURL(read.picture) });
  }
}
