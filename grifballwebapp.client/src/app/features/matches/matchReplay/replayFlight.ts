import { signal } from '@angular/core';
import { flyKeys } from './replayKeys';

type Triple = [number, number, number];

/** How fast the free camera flies unless told otherwise, and at least and at most, in meters a second. */
export const flightPace = 14;
export const slowestPace = 2;
export const fastestPace = 60;
/** How many times faster it flies with Shift held. */
const faster = 3;
/** How quickly it comes to its speed, and to a stop: the share of the way left, a second (as a rate). */
const gathers = 9;
/** Slower than this (meters a second) with nothing pressed, it stands. */
const stands = 0.02;
/** How far a pixel turns the view, in radians: dragged, and moved with the mouse caught (which is not let go of to move again). */
export const turnDragged = 0.005;
export const turnCaught = 0.0022;
/** How far up or down it may look, in radians. */
const steepest = 1.5;
/** What a pixel of the wheel does to the speed: about a sixth a notch. */
const pacePerPixel = 0.0015;
/** A wheel that counts lines, not pixels (WheelEvent.deltaMode): so many pixels a line. */
const pixelsPerLine = 33;

/** Where the free camera is turned to, and how far it goes, over a frame. */
export interface FlightStep { turn: number, tilt: number, by: Triple }

/**
 * The free camera's flight, as a game's: what is held or pushed gives where it wants to go, and it gathers speed that way
 * and comes to rest smoothly. The player's keys, mouse, touches and gamepad push it; the scene asks it for each frame.
 * Axes are the scene's: meters, y up; `turn` about the upright and `tilt` up, in radians, 0 looking along -z.
 */
export class ReplayFlight {
  /** How fast it flies, in meters a second (Shift aside). */
  readonly pace = signal(flightPace);
  private turn = 0;
  private tilt = 0;
  private fast = false;
  /** A gamepad asks for more speed, as Shift does. */
  boosted = false;
  private readonly held = new Set<string>();
  /** Where each stick (a thumb's, a gamepad's) pushes: to the right, up and ahead, each from -1 to 1. */
  private readonly pushes = new Map<string, Triple>();
  private going: Triple = [0, 0, 0];

  /** `smooth` false: at its speed and at rest at once (a visitor who asked for less motion). */
  constructor(private readonly smooth = true) {}

  /** Starts from a view: looking along `direction` (a unit vector), at rest. */
  aim([x, y, z]: Readonly<Triple>): void {
    this.turn = Math.atan2(-x, -z);
    this.tilt = Math.max(-steepest, Math.min(steepest, Math.asin(Math.max(-1, Math.min(1, y)))));
    this.going = [0, 0, 0];
  }

  /** Turns the view by so many pixels to the right and down, each worth `perPixel` radians. */
  look(right: number, down: number, perPixel: number): void {
    this.turn -= right * perPixel;
    this.tilt = Math.max(-steepest, Math.min(steepest, this.tilt - down * perPixel));
  }

  press(code: string, shift: boolean): void {
    if (code in flyKeys) this.held.add(code);
    this.fast = shift;
  }

  release(code: string, shift: boolean): void {
    this.held.delete(code);
    this.fast = shift;
  }

  /** A stick is pushed so far to the right, up and ahead (each -1 to 1); all 0 when it is let go of. */
  push(stick: string, by: Triple): void {
    if (by.some(v => v !== 0)) this.pushes.set(stick, by);
    else this.pushes.delete(stick);
  }

  /** Nothing is held any more (the player lost the keyboard). */
  letGo(): void {
    this.held.clear();
    this.pushes.clear();
    this.fast = this.boosted = false;
  }

  /** The wheel turned: away from the visitor is faster. */
  wheel(delta: number, lines: boolean): void {
    const pace = this.pace() * Math.exp(-delta * (lines ? pixelsPerLine : 1) * pacePerPixel);
    this.pace.set(Math.min(fastestPace, Math.max(slowestPace, pace)));
  }

  /** Where it is asked to go, in the scene's axes: at most 1 long. */
  private wanted(): Triple {
    let [right, up, ahead] = [0, 0, 0];
    for (const [x, y, z] of [...[...this.held].map(code => flyKeys[code]), ...this.pushes.values()]) {
      right += x;
      up += y;
      ahead += z;
    }
    // Ahead is where it looks, up and down too; up is straight up whatever it looks at
    const [sinTurn, cosTurn, level] = [Math.sin(this.turn), Math.cos(this.turn), Math.cos(this.tilt)];
    const by: Triple = [right * cosTurn - ahead * sinTurn * level, up + ahead * Math.sin(this.tilt), -right * sinTurn - ahead * cosTurn * level];
    const length = Math.hypot(...by);
    return length > 1 ? [by[0] / length, by[1] / length, by[2] / length] : by;
  }

  /** The next frame, so many seconds after the last. */
  step(seconds: number): FlightStep {
    const speed = this.pace() * (this.fast || this.boosted ? faster : 1);
    const share = this.smooth ? 1 - Math.exp(-gathers * seconds) : 1;
    const wanted = this.wanted();
    this.going = this.going.map((now, i) => now + (wanted[i] * speed - now) * share) as Triple;
    if (wanted.every(v => v === 0) && Math.hypot(...this.going) < stands) this.going = [0, 0, 0];
    return { turn: this.turn, tilt: this.tilt, by: this.going.map(v => v * seconds) as Triple };
  }
}
