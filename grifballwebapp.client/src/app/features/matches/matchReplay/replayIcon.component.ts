import { ChangeDetectionStrategy, Component, computed, input } from '@angular/core';

/** The player's icons, each a path on a 24 by 24 box. */
const paths = {
  play: 'M7 4v16l13-8z',
  pause: 'M6 4h4v16H6zM14 4h4v16h-4z',
  again: 'M12 5V1L7 6l5 5V7a5 5 0 1 1-5 5H5a7 7 0 1 0 7-7z',
  back: 'M12 5v14L3 12zM21 5v14l-9-7z',
  forward: 'M12 5v14l9-7zM3 5v14l9-7z',
  previousEvent: 'M4 5h3v14H4zM20 5v14L8 12z',
  nextEvent: 'M17 5h3v14h-3zM4 5v14l12-7z',
  previous: 'M15 5v14l-8-7z',
  next: 'M9 5v14l8-7z',
  camera: 'M3 7h11v10H3zM16 11l5-4v10l-5-4z',
  record: 'M12 5a7 7 0 1 0 0 14 7 7 0 0 0 0-14z',
  settings: 'M3 6h9v2H3zM16 6h5v2h-5zM13 4h2v6h-2zM3 16h3v2H3zM10 16h11v2H10zM7 14h2v6H7z',
  help: 'M11 17h2v2h-2zM12 4a4.5 4.5 0 0 0-4.5 4.5h2a2.5 2.5 0 1 1 3.9 2C12 11.500 11 12.200 11 14v1h2v-1c0-.9.6-1.300 1.600-2.100A4.500 4.500 0 0 0 12 4z',
  hide: 'M3 4.300 4.300 3 21 19.700 19.700 21l-3.400-3.400A11 11 0 0 1 12 18.500C6 18.500 2.500 13.500 1.500 12a19 19 0 0 1 4.700-5.100zM12 5.500c6 0 9.500 5 10.500 6.500a19 19 0 0 1-3.300 4L9.300 6.100A10 10 0 0 1 12 5.500z',
  enter: 'M4 4h6v2H6v4H4zM14 4h6v6h-2V6h-4zM4 14h2v4h4v2H4zM18 14h2v6h-6v-2h4z',
  leave: 'M8 4h2v6H4V8h4zM14 4h2v4h4v2h-6zM4 14h6v6H8v-4H4zM14 14h6v2h-4v4h-2z',
  sound: 'M3 9v6h4l6 5V4L7 9zM15.500 8.500v7a4 4 0 0 0 0-7zM15.500 4v2a6.500 6.500 0 0 1 0 12v2a8.500 8.500 0 0 0 0-16z',
  silent: 'M3 9v6h4l6 5V4L7 9zM15 9.400 16.400 8l2.100 2.100L20.600 8 22 9.400 19.900 11.500 22 13.600 20.600 15l-2.100-2.100L16.400 15 15 13.600l2.100-2.100z',
  up: 'M12 6l8 11H4z',
  down: 'M12 18L4 7h16z',
} as const;

export type ReplayIcon = keyof typeof paths;

/** An icon of the replay's player: a picture alone, so whatever it is on has a name of its own. */
@Component({
  selector: 'app-replay-icon',
  template: '<svg viewBox="0 0 24 24" aria-hidden="true" focusable="false"><path [attr.d]="path()" /></svg>',
  styles: ':host { display: inline-flex; } svg { width: 1.3em; height: 1.3em; fill: currentColor; }',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class ReplayIconComponent {
  readonly name = input.required<ReplayIcon>();
  protected readonly path = computed(() => paths[this.name()]);
}
