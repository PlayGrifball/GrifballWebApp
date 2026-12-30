import { ChangeDetectionStrategy, Component, computed, inject, input, model, output } from '@angular/core';
import { ReplayChoicesComponent } from './replayChoices.component';
import { ReplayClipsComponent } from './replayClips.component';
import { ReplayFeedComponent } from './replayFeed.component';
import { ReplayFlight } from './replayFlight';
import { ReplayHintsComponent } from './replayHints.component';
import { ReplayIconComponent } from './replayIcon.component';
import { ReplayLightComponent } from './replayLight.component';
import { barHints, cameras, PlayerCommand } from './replayKeys';
import { ReplayPlayback } from './replayPlayback';
import { ReplayRosterComponent } from './replayRoster.component';
import { ReplayScoreComponent } from './replayScore.component';
import { ReplayTimelineComponent } from './replayTimeline.component';
import { ReplayTransportComponent } from './replayTransport.component';

/** The menus of the overlay's bar. */
export type OverlayMenu = 'camera' | 'player' | 'speed' | 'clip' | 'settings';

/**
 * What lies over the picture in full screen, as in a game's theater: the score and the kills at the top, which stay, and at
 * the bottom whom the camera is with, the film and its buttons, which come and go with the visitor (`awake`).
 */
@Component({
  selector: 'app-replay-overlay',
  imports: [ReplayChoicesComponent, ReplayClipsComponent, ReplayFeedComponent, ReplayHintsComponent, ReplayIconComponent, ReplayLightComponent, ReplayRosterComponent, ReplayScoreComponent, ReplayTimelineComponent, ReplayTransportComponent],
  templateUrl: './replayOverlay.component.html',
  styleUrl: './replayOverlay.component.scss',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class ReplayOverlayComponent {
  protected readonly playback = inject(ReplayPlayback);
  private readonly flight = inject(ReplayFlight);
  /** Whether the bar is shown. */
  readonly awake = input.required<boolean>();
  /** The menu that is open. */
  readonly menu = model<OverlayMenu | null>(null);
  readonly asked = output<PlayerCommand>();

  protected readonly flat = computed(() => this.playback.view() === '2d');
  protected readonly free = computed(() => !this.flat() && this.playback.camera() === 'free');
  protected readonly pace = computed(() => Math.round(this.flight.pace()));
  protected readonly cameraName = computed(() => (this.flat() ? 'From above' : cameras.find(({ mode }) => mode === this.playback.camera())?.name));
  protected readonly hints = computed(() => barHints(this.playback.camera(), this.flat()));

  protected toggle(menu: OverlayMenu): void {
    this.menu.update(open => (open === menu ? null : menu));
  }
}
