import { ChangeDetectionStrategy, Component, computed, inject } from '@angular/core';
import { lightRanges, OwnLight } from './gameOwnLight';
import { ReplayChoicesComponent } from './replayChoices.component';
import { ReplayPlayback } from './replayPlayback';

type Slider = keyof typeof lightRanges;
const sliders: readonly { of: Slider, name: string, unit: string }[] = [
  { of: 'turn', name: 'Sun, way round', unit: '°' }, { of: 'height', name: 'Sun, height', unit: '°' }, { of: 'sun', name: 'Sun, strength', unit: '×' }, { of: 'sky', name: 'Sky, strength', unit: '×' },
];

/** The light on the theater's court: the game's, or one of the visitor's own, with what there is to change of it. On the page and in a menu in full screen. */
@Component({
  selector: 'app-replay-light',
  imports: [ReplayChoicesComponent],
  template: `
    <app-replay-choices of="light" [titled]="true" />
    @if (playback.ownLight(); as light) {
      <div class="rg">
        @for (item of settings(); track item.of) {
          <label class="rg-one">
            <span>{{item.name}} <b>{{item.value}}{{item.unit}}</b></span>
            <input type="range" [min]="item.from" [max]="item.to" [step]="item.step" [value]="item.value" (input)="slide(item.of, $event)">
          </label>
        }
        <label class="rg-one">
          <span>Sun, color</span>
          <input type="color" [value]="light.color" (input)="playback.changeLight({ color: valueOf($event) })">
        </label>
      </div>
    }`,
  styleUrl: './replayLight.component.scss',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class ReplayLightComponent {
  protected readonly playback = inject(ReplayPlayback);
  protected readonly settings = computed(() => {
    const light = this.playback.ownLight();
    return light ? sliders.map(slider => ({ ...slider, ...lightRanges[slider.of], value: light[slider.of] })) : [];
  });

  protected valueOf(event: Event): string {
    return (event.target as HTMLInputElement).value;
  }

  protected slide(of: Slider, event: Event): void {
    this.playback.changeLight({ [of]: Number(this.valueOf(event)) } as Partial<OwnLight>);
  }
}
