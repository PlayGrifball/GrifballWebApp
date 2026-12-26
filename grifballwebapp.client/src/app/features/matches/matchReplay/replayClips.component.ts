import { ChangeDetectionStrategy, Component, inject } from '@angular/core';
import { ReplayClips } from './replayClips';
import { ReplayIconComponent } from './replayIcon.component';

/** A clip's controls: the camera's points, a look at its way through them, and the video. On the page and in a menu in full screen. */
@Component({
  selector: 'app-replay-clips',
  imports: [ReplayIconComponent],
  templateUrl: './replayClips.component.html',
  styleUrl: './replayClips.component.scss',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class ReplayClipsComponent {
  protected readonly clips = inject(ReplayClips);
}
