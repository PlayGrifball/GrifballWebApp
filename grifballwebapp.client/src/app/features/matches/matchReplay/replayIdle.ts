import { signal } from '@angular/core';

/** How long the overlay stays after the last move of the mouse or press of a key, in milliseconds. */
export const awakeFor = 3000;

/** Whether the visitor did something lately: what the overlay in full screen comes and goes by. */
export class ReplayIdle {
  readonly awake = signal(true);
  private timer: ReturnType<typeof setTimeout> | undefined;

  /** The visitor did something. */
  stir(): void {
    clearTimeout(this.timer);
    this.awake.set(true);
    this.timer = setTimeout(() => this.awake.set(false), awakeFor);
  }

  /** At rest at once (a tap on the picture sends the overlay away). */
  rest(): void {
    clearTimeout(this.timer);
    this.awake.set(false);
  }

  dispose(): void {
    clearTimeout(this.timer);
  }
}
