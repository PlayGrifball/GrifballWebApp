/** The player's keys: what each does, and how they are written where the player tells of them. */
import type { CameraMode } from './replayScene';

/** What a key, a button or a gamepad can ask of the player. */
export type PlayerCommand =
  | 'play' | 'back' | 'forward' | 'stepBack' | 'stepForward' | 'previousEvent' | 'nextEvent' | 'eventChoice'
  | 'slower' | 'faster' | 'previousPlayer' | 'nextPlayer' | 'nextCamera' | CameraMode
  | 'outlines' | 'pose' | 'sound' | 'point' | 'record' | 'interface' | 'help' | 'fullScreen';

/** The cameras, in the order of their keys (1 to 8) and their buttons. */
export const cameras: readonly { mode: CameraMode, name: string }[] = [
  { mode: 'orbit', name: 'Court' },
  { mode: 'top', name: 'Top' },
  { mode: 'free', name: 'Free' },
  { mode: 'follow', name: 'Follow' },
  { mode: 'third', name: 'Third person' },
  { mode: 'first', name: 'First person' },
  { mode: 'helmet', name: 'Behind helmet' },
  { mode: 'visor', name: 'Visor' },
];

/** By the key's place on the keyboard (KeyboardEvent.code), so W A S D lie together whatever the layout. */
const commands: Record<string, PlayerCommand> = {
  Space: 'play', ArrowLeft: 'back', ArrowRight: 'forward', Comma: 'stepBack', Period: 'stepForward',
  KeyB: 'previousEvent', KeyN: 'nextEvent', KeyG: 'eventChoice', Minus: 'slower', Equal: 'faster',
  KeyZ: 'previousPlayer', KeyX: 'nextPlayer', KeyV: 'nextCamera',
  Digit1: 'orbit', Digit2: 'top', Digit3: 'free', Digit4: 'follow', Digit5: 'third', Digit6: 'first', Digit7: 'helmet', Digit8: 'visor',
  KeyK: 'point', KeyR: 'record',
  KeyO: 'outlines', KeyP: 'pose', KeyU: 'interface', KeyH: 'help', KeyM: 'sound', Slash: 'help', KeyF: 'fullScreen',
};

/** The keys that fly the free camera: to the right, up and ahead. */
export const flyKeys: Record<string, readonly [number, number, number]> = {
  KeyW: [0, 0, 1], KeyS: [0, 0, -1], KeyA: [-1, 0, 0], KeyD: [1, 0, 0], KeyE: [0, 1, 0], KeyQ: [0, -1, 0], KeyC: [0, -1, 0],
};

/** What a pressed key asks for; null for a key that is not the player's, or one pressed with Ctrl, Alt or Command (the browser's). */
export function commandOf(event: Pick<KeyboardEvent, 'code' | 'ctrlKey' | 'metaKey' | 'altKey'>): PlayerCommand | null {
  if (event.ctrlKey || event.metaKey || event.altKey) return null;
  return commands[event.code] ?? null;
}

/** Whether a key pressed there is written into it, or picks from it: not the player's then. The timeline's slider is the player's. */
export function writesInto(target: EventTarget | null): boolean {
  if (!(target instanceof HTMLElement)) return false;
  if (target instanceof HTMLInputElement) return target.type !== 'range';
  return target instanceof HTMLTextAreaElement || target instanceof HTMLSelectElement || target.isContentEditable;
}

/** Keys and what they do, as the player tells it. */
export interface KeyHint { keys: readonly string[], does: string }

const flying: readonly KeyHint[] = [
  { keys: ['W', 'A', 'S', 'D'], does: 'Fly where you look' },
  { keys: ['Mouse'], does: 'Look around' },
  { keys: ['E', 'Q'], does: 'Up, down' },
  { keys: ['Shift'], does: 'Faster' },
  { keys: ['Wheel'], does: 'Flying speed' },
];

/** The free camera's controls, for the panel shown on turning to it: by touch, or with keys and the mouse, caught by the picture or not (then a drag looks around). */
export function flightHints(touch: boolean, caught: boolean, keepsEsc: boolean): readonly KeyHint[] {
  if (touch) return [{ keys: ['Left thumb'], does: 'Fly' }, { keys: ['Right thumb'], does: 'Look around' }, { keys: ['▲', '▼'], does: 'Up, down' }];
  return [...flying, caught ? { keys: [keepsEsc ? 'Esc' : 'Click'], does: 'Free the mouse' } : { keys: ['Click'], does: 'Catch the mouse (or drag to look)' }];
}

/** Every key, in groups, for the help. */
export const keyGroups: readonly { name: string, hints: readonly KeyHint[] }[] = [
  { name: 'Film', hints: [
    { keys: ['Space'], does: 'Play, pause' },
    { keys: ['←', '→'], does: 'Back, forward 5 s; hold to rewind or fast forward' },
    { keys: [',', '.'], does: 'One step back, forward (paused)' },
    { keys: ['−', '='], does: 'Slower, faster' },
    { keys: ['B', 'N'], does: 'Previous, next event' },
    { keys: ['G'], does: 'Events: goals alone, or all' },
    { keys: ['M'], does: 'Sound on, off' },
  ] },
  { name: 'Camera', hints: [
    { keys: ['V'], does: 'Next camera' },
    { keys: ['1 – 8'], does: 'Court, Top, Free, Follow, Third, First, Behind helmet, Visor' },
    { keys: ['Z', 'X'], does: 'Previous, next player' },
    { keys: ['O'], does: 'Outlines' },
    { keys: ['P'], does: 'Pose a Spartan (theater), and stop' },
  ] },
  { name: 'Clip', hints: [
    { keys: ['K'], does: 'Set a camera point' },
    { keys: ['R'], does: 'Record a video, and stop it' },
  ] },
  { name: 'Free camera', hints: [...flying, { keys: ['Click'], does: 'Catch the mouse, or free it' }] },
  { name: 'Screen', hints: [
    { keys: ['F'], does: 'Full screen' },
    { keys: ['U'], does: 'Hide everything, and bring it back' },
    { keys: ['H'], does: 'This help' },
    { keys: ['Esc'], does: 'Free the mouse, or leave full screen' },
  ] },
];

/** The keys worth knowing now, for the line under the film bar: they change with the camera. */
export function barHints(camera: CameraMode, flat: boolean): readonly KeyHint[] {
  const film: KeyHint[] = [{ keys: ['Space'], does: 'Play' }, { keys: ['←', '→'], does: 'Hold to scan' }, { keys: ['B', 'N'], does: 'Events' }];
  const screen: KeyHint[] = [{ keys: ['U'], does: 'Hide' }, { keys: ['H'], does: 'All keys' }];
  if (flat) return [...film, { keys: ['Z', 'X'], does: 'Player' }, ...screen];
  if (camera === 'free') return [{ keys: ['W', 'A', 'S', 'D'], does: 'Fly' }, { keys: ['E', 'Q'], does: 'Up, down' }, { keys: ['Shift'], does: 'Faster' }, { keys: ['Wheel'], does: 'Speed' }, { keys: ['V'], does: 'Camera' }, ...screen];
  return [...film, { keys: ['Z', 'X'], does: 'Player' }, { keys: ['V'], does: 'Camera' }, { keys: ['W', 'A', 'S', 'D'], does: 'Fly free' }, ...screen];
}
