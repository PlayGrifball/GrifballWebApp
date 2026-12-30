import { barHints, commandOf, flightHints, flyKeys, keyGroups, writesInto } from './replayKeys';

const pressed = (code: string, held: Partial<KeyboardEvent> = {}) => commandOf({ code, ctrlKey: false, metaKey: false, altKey: false, ...held });
const names = (hints: readonly { does: string }[]) => hints.map(hint => hint.does);

describe('the player\'s keys', () => {
  it('ask for what the help says, and nothing with Ctrl, Alt or Command: those are the browser\'s', () => {
    expect(['Space', 'ArrowLeft', 'KeyN', 'KeyF', 'Digit3', 'Slash', 'Digit7', 'Digit8', 'KeyP'].map(code => pressed(code))).toEqual(['play', 'back', 'nextEvent', 'fullScreen', 'free', 'help', 'helmet', 'visor', 'pose']);
    expect(pressed('KeyW')).toBeNull();
    expect([pressed('KeyF', { ctrlKey: true }), pressed('KeyF', { metaKey: true }), pressed('ArrowLeft', { altKey: true })]).toEqual([null, null, null]);
  });

  it('are none that also fly', () => {
    for (const code of Object.keys(flyKeys)) expect(pressed(code)).withContext(code).toBeNull();
  });

  it('are not the player\'s where something is written, but are on its slider', () => {
    const made = (tag: string, set: Partial<HTMLInputElement> = {}) => Object.assign(document.createElement(tag), set);
    expect([made('input'), made('textarea'), made('select')].map(writesInto)).toEqual([true, true, true]);
    expect([made('input', { type: 'range' }), made('button'), document, null].map(writesInto)).toEqual([false, false, false, false]);
    const edited = made('div');
    document.body.append(edited);
    edited.contentEditable = 'true';
    expect(writesInto(edited)).toBeTrue();
    edited.remove();
  });

  it('are told by the camera: flying in the free one, the film\'s in the others, no camera\'s from above', () => {
    expect(names(barHints('free', false))).toContain('Up, down');
    expect(names(barHints('orbit', false))).toContain('Fly free');
    expect(names(barHints('orbit', true))).not.toContain('Camera');
    expect(keyGroups.map(group => group.name)).toEqual(['Film', 'Camera', 'Clip', 'Free camera', 'Screen']);
  });

  it('tell how to fly by thumbs, and how the mouse is caught and freed', () => {
    expect(flightHints(true, false, false)[0].keys).toEqual(['Left thumb']);
    expect(flightHints(false, false, true).at(-1)?.does).toContain('Catch the mouse');
    expect(flightHints(false, true, true).at(-1)?.keys).toEqual(['Esc']);
    expect(flightHints(false, true, false).at(-1)?.keys).toEqual(['Click']);
  });
});
