import { ChangeDetectionStrategy, Component, inject } from '@angular/core';
import { ReplayPlayback } from './replayPlayback';

/** The match's players, who is down, and which the camera is with: a click picks one. */
@Component({
  selector: 'app-replay-roster',
  template: `
    <ul class="mr-roster" aria-label="Players">
      @for (entry of playback.roster(); track entry.player.id) {
        <li>
          <button type="button" class="mr-player" [class.mr-player--first]="entry.player.team === 0" [class.mr-player--second]="entry.player.team === 1"
            [class.mr-player--dead]="!entry.alive" [attr.aria-pressed]="playback.selected() === entry.player.id" (click)="playback.select(entry.player.id)">
            <span class="mr-player__dot" aria-hidden="true"></span>
            <span class="mr-player__name">{{entry.player.name}}</span>
            @if (!entry.alive) {
              <span class="mr-player__state">down</span>
            }
          </button>
        </li>
      }
    </ul>`,
  styleUrl: './replayRoster.component.scss',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class ReplayRosterComponent {
  protected readonly playback = inject(ReplayPlayback);
}
