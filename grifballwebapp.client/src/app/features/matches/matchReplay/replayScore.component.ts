import { ChangeDetectionStrategy, Component, inject } from '@angular/core';
import { ReplayPlayback } from './replayPlayback';

/** Both teams' score and the match's clock at top middle in full screen, with a pip for each player: filled while they live. */
@Component({
  selector: 'app-replay-score',
  template: `
    <div class="rs">
      @for (side of playback.sides(); track side.team) {
        <div class="rs-side" [class.rs-side--first]="side.team === 0" [class.rs-side--second]="side.team === 1">
          <span class="rs-name">{{side.name}}</span>
          <span class="rs-points">{{side.score}}</span>
          <span class="rs-pips" aria-hidden="true">
            @for (entry of side.players; track entry.player.id) {
              <span class="rs-pip" [class.rs-pip--down]="!entry.alive"></span>
            }
          </span>
        </div>
      }
      <span class="rs-clock">{{playback.clock()}}</span>
    </div>`,
  styleUrl: './replayScore.component.scss',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class ReplayScoreComponent {
  protected readonly playback = inject(ReplayPlayback);
}
