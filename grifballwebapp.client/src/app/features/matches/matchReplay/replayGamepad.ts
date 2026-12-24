import type { PlayerCommand } from './replayKeys';

/** What a gamepad is doing now: its sticks and triggers, and the buttons just pressed. */
export interface PadReading {
  /** How far it flies to the right, up and ahead, each -1 to 1. */
  fly: [number, number, number],
  /** How far it turns the view to the right and down, each -1 to 1. */
  look: [number, number],
  /** Its left stick is pressed in: faster. */
  fast: boolean,
  commands: PlayerCommand[],
}

/** The standard gamepad's buttons (the W3C's order), as the game's theater has them as near as may be. */
const buttons: Record<number, PlayerCommand> = {
  0: 'play', // A
  1: 'interface', // B
  2: 'outlines', // X
  3: 'nextCamera', // Y
  4: 'back', // the bumpers
  5: 'forward',
  8: 'help',
  9: 'fullScreen',
  12: 'previousPlayer', // the directional pad, up and down
  13: 'nextPlayer',
  14: 'previousEvent', // and left and right
  15: 'nextEvent',
};
const [leftTrigger, rightTrigger, leftStick] = [6, 7, 10];
/** A stick this near its middle is let go of. */
const deadZone = 0.15;

/** A stick's push past its dead zone, finer near the middle. */
const pushed = (axis = 0) => {
  const past = Math.max(0, Math.abs(axis) - deadZone) / (1 - deadZone);
  return Math.sign(axis) * past * past || 0;
};

/** The part of a Gamepad read here. */
export type PadState = { readonly axes: readonly number[], readonly buttons: readonly { readonly pressed: boolean, readonly value: number }[] };

/** Reads a gamepad; `before` holds the buttons down at the last reading, and is brought up to date. */
export function readPad(pad: PadState, before: Set<number>): PadReading {
  const commands: PlayerCommand[] = [];
  for (const [button, command] of Object.entries(buttons)) {
    const at = Number(button);
    const down = pad.buttons[at]?.pressed ?? false;
    if (down && !before.has(at)) commands.push(command);
    if (down) before.add(at);
    else before.delete(at);
  }
  return {
    fly: [pushed(pad.axes[0]), pushed(pad.buttons[rightTrigger]?.value) - pushed(pad.buttons[leftTrigger]?.value), -pushed(pad.axes[1]) || 0],
    look: [pushed(pad.axes[2]), pushed(pad.axes[3])],
    fast: pad.buttons[leftStick]?.pressed ?? false,
    commands,
  };
}
