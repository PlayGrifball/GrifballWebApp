import { ChangeDetectionStrategy, Component, computed, inject, input } from '@angular/core';
import { cameras } from './replayKeys';
import { ReplayPlayback, replaySpeeds } from './replayPlayback';

/** What there is to choose of the replay's view. */
export type ReplayChoice = 'view' | 'camera' | 'speed' | 'court' | 'outlines' | 'shown' | 'events';

interface ChoiceOption { name: string, on: boolean, choose: () => void }

/** One choice as a row of buttons, the picked one pressed: under the picture on the page, and in the menus in full screen. */
@Component({
  selector: 'app-replay-choices',
  template: `
    <div class="rc" role="group" [attr.aria-label]="label()">
      @for (option of options(); track option.name) {
        <button type="button" class="hud-btn rc-btn" [attr.aria-pressed]="option.on" (click)="option.choose()">{{option.name}}</button>
      }
    </div>`,
  styleUrl: './replayChoices.component.scss',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class ReplayChoicesComponent {
  private readonly playback = inject(ReplayPlayback);
  readonly of = input.required<ReplayChoice>();

  protected readonly label = computed(() => labels[this.of()]);
  protected readonly options = computed(() => choices[this.of()](this.playback));
}

const labels: Record<ReplayChoice, string> = {
  view: 'View', camera: 'Camera', speed: 'Playback speed', court: 'Court', outlines: 'Outlines', shown: 'Shown on the court', events: 'Events to stop at',
};

const choices: Record<ReplayChoice, (playback: ReplayPlayback) => ChoiceOption[]> = {
  view: playback => ([['2d', '2D'], ['3d', '3D'], ['theater', 'Theater']] as const).map(([view, name]) => ({ name, on: playback.view() === view, choose: () => playback.view.set(view) })),
  camera: playback => cameras.map(({ mode, name }) => ({ name, on: playback.camera() === mode, choose: () => playback.hold(mode) })),
  speed: playback => replaySpeeds.map(speed => ({ name: `${speed}×`, on: playback.speed() === speed, choose: () => playback.speed.set(speed) })),
  court: playback => ([['real', 'Real map'], ['plain', 'Plain court']] as const).map(([map, name]) => ({ name, on: playback.map() === map, choose: () => playback.chooseMap(map) })),
  outlines: playback => ([[true, 'Outlines on'], [false, 'Outlines off']] as const).map(([on, name]) => ({ name, on: playback.outlines() === on, choose: () => playback.chooseOutlines(on) })),
  shown: ({ names, trails }) => ([['Names', names], ['Trails', trails]] as const).map(([name, shown]) => ({ name, on: shown(), choose: () => shown.set(!shown()) })),
  events: playback => ([['goals', 'Goals'], ['all', 'Goals and deaths']] as const).map(([events, name]) => ({ name, on: playback.eventChoice() === events, choose: () => playback.chooseEvents(events) })),
};
