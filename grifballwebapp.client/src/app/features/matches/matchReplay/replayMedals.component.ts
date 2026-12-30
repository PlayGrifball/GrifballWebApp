import { ChangeDetectionStrategy, Component, computed, inject } from '@angular/core';
import { ReplayMedalFeed } from './replayMedalFeed';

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
  private readonly feed = inject(ReplayMedalFeed);

  protected readonly shown = computed(() => {
    const pictures = this.feed.pictures();
    if (!pictures) return [];
    const { sheet: { columns }, rows, url } = pictures;
    return this.feed.shown().map(({ key, pose, name, column, row }) => ({
      key, pose, name, image: `url("${url}")`, sheet: `${columns * 100}% ${rows * 100}%`,
      place: `${column / (columns - 1) * 100}% ${row / Math.max(rows - 1, 1) * 100}%`,
    }));
  });
}
