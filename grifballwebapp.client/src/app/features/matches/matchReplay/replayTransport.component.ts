import { ChangeDetectionStrategy, Component, computed, inject, input } from '@angular/core';
import { ReplayIconComponent } from './replayIcon.component';
import { ReplayPlayback } from './replayPlayback';

/** How far the skip buttons move, in seconds. */
const skipSeconds = 10;

/** The film's own buttons: play, ten seconds either way, and the events either way; in words on the page, as icons in full screen. */
@Component({
  selector: 'app-replay-transport',
  imports: [ReplayIconComponent],
  templateUrl: './replayTransport.component.html',
  styleUrl: './replayTransport.component.scss',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class ReplayTransportComponent {
  protected readonly playback = inject(ReplayPlayback);
  /** As icons, without words. */
  readonly icons = input(false);

  /** What the play button does now. */
  protected readonly play = computed(() => {
    if (this.playback.playing()) return { icon: 'pause', name: 'Pause' } as const;
    return this.playback.atEnd() ? { icon: 'again', name: 'Play again' } as const : { icon: 'play', name: 'Play' } as const;
  });
  protected readonly event = computed(() => (this.playback.eventChoice() === 'goals' ? 'goal' : 'event'));

  protected skip(direction: 1 | -1): void {
    this.playback.skip(direction * skipSeconds);
  }
}
