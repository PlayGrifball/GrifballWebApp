import { ChangeDetectionStrategy, Component, input } from '@angular/core';
import type { KeyHint } from './replayKeys';

/** Keys and what each does: in a line under the film bar, or one under the other in the help. */
@Component({
  selector: 'app-replay-hints',
  template: `
    @for (hint of hints(); track hint.does) {
      <span class="rh"><span class="rh-keys">@for (key of hint.keys; track key) {<kbd>{{key}}</kbd>}</span> {{hint.does}}</span>
    }`,
  styleUrl: './replayHints.component.scss',
  changeDetection: ChangeDetectionStrategy.OnPush,
  host: { '[class.stacked]': 'stacked()' },
})
export class ReplayHintsComponent {
  readonly hints = input.required<readonly KeyHint[]>();
  readonly stacked = input(false);
}
