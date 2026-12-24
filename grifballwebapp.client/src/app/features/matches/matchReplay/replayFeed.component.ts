import { ChangeDetectionStrategy, Component, inject } from '@angular/core';
import { ReplayPlayback } from './replayPlayback';

/** The last few kills: under the picture on the page, and at its top right in full screen. */
@Component({
  selector: 'app-replay-feed',
  template: `
    <ol class="mr-feed" aria-label="Recent kills">
      @for (line of playback.feed(); track line.tick + '-' + line.victim?.id) {
        <li class="mr-feed__line">
          @if (line.killer) {
            <span [class.mr-first]="line.killer.team === 0" [class.mr-second]="line.killer.team === 1">{{line.killer.name}}</span>
            <span class="mr-feed__verb">killed</span>
          }
          <span [class.mr-first]="line.victim?.team === 0" [class.mr-second]="line.victim?.team === 1">{{line.victim?.name ?? 'A player'}}</span>
          @if (!line.killer) {
            <span class="mr-feed__verb">died</span>
          }
          @if (line.weapon) {
            <span class="mr-feed__weapon">· {{line.weapon}}</span>
          }
        </li>
      } @empty {
        <li class="mr-feed__line mr-feed__line--none">No kills in the last few seconds.</li>
      }
    </ol>`,
  styleUrl: './replayFeed.component.scss',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class ReplayFeedComponent {
  protected readonly playback = inject(ReplayPlayback);
}
