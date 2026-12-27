import { readReplay } from './replayFile';
import { sampleReplayFile } from './replayFile.testing';
import { Cue, cuesBetween, cuesOf, Ears, recordingsOf, replaySounds, SoundSheet } from './replaySounds';

const replayOf = (weapon: string, melee: number[][]) => readReplay(sampleReplayFile({
  weapons: [0, 1].map(player => ({ tick: 600, player, weapon })), actions: { jump: [], melee, thrust: [], sprint: [] },
}));
const heard = (cues: readonly Cue[]) => cues.map(c => [Math.round(c.tick), c.player, c.sound]);

describe('replaySounds', () => {
  it('has a hammer\'s swing and its blast, a sword\'s lunge and its hum, and each weapon drawn, when the game plays them', () => {
    expect(heard(cuesOf(replayOf('Gravity Hammer', [[700, 0]]))).filter(c => c[1] === 0)).toEqual([
      [600, 0, 'hammerDraw'], [620, 0, 'hammerReady'], [700, 0, 'hammerSwing'], [736, 0, 'hammerBlast']]);
    expect(heard(cuesOf(replayOf('Energy Sword', [[700, 0]]))).filter(c => c[1] === 0)).toEqual([
      [600, 0, 'hammerDraw'], [624, 0, 'swordReady'], [700, 0, 'swordLunge'], [714, 0, 'swordHum']]);
  });

  it('is silent for the ball, and for who died before it would play', () => {
    // Ana carries the ball from 900 to 1100, Bo dies at 1200
    expect(heard(cuesOf(replayOf('Gravity Hammer', [[1000, 0], [1190, 1]]))).slice(4)).toEqual([[1190, 1, 'hammerSwing']]);
  });

  it('plays what lies between two frames, and nothing for a step back or a jump', () => {
    const cues: Cue[] = [10, 20, 30].map(tick => ({ tick, player: 0, sound: 'a' }));
    expect(cuesBetween(cues, 10, 20, 30).map(c => c.tick)).toEqual([20]);
    expect(cuesBetween(cues, 20, 10, 30)).toEqual([]);
    expect(cuesBetween(cues, 0, 40, 30)).toEqual([]);
  });

  const sheet: SoundSheet = { events: { hammerSwing: [[[0, 0.5], [1, 0.4]], [[2, 0.3]]], empty: [[]] } };

  it('takes one recording of each layer, the same one each time', () => {
    const cue: Cue = { tick: 700, player: 0, sound: 'hammerSwing' };
    const [first, second, ...more] = recordingsOf(sheet, cue);
    expect(more).toEqual([]);
    expect(sheet.events['hammerSwing'][0]).toContain(first);
    expect(second).toEqual([2, 0.3]);
    expect(recordingsOf(sheet, cue)).toEqual([first, second]);
    expect(recordingsOf(sheet, { ...cue, sound: 'empty' })).toEqual([]);
    expect(recordingsOf(sheet, { ...cue, sound: 'unheard of' })).toEqual([]);
  });

  /** A browser's sound, as far as the replay uses it. */
  const fakeContext = () => {
    const started: { at: number, length: number, rate: number, place: number[] | null }[] = [];
    const value = () => ({ value: 0 });
    const listener = { positionX: value(), positionY: value(), positionZ: value(), forwardX: value(), forwardY: value(), forwardZ: value(), upX: value(), upY: value(), upZ: value() };
    const context = {
      listener, destination: {}, resume: jasmine.createSpy('resume').and.resolveTo(), suspend: jasmine.createSpy('suspend').and.resolveTo(), close: jasmine.createSpy('close').and.resolveTo(),
      createGain: () => ({ gain: value(), connect: () => undefined }), decodeAudioData: () => Promise.resolve({}),
      createPanner: () => ({ kind: 'panner', positionX: value(), positionY: value(), positionZ: value(), connect: () => undefined }),
      createBufferSource: () => {
        const source = {
          playbackRate: { value: 1 }, to: null as { kind?: string, positionX: { value: number }, positionZ: { value: number } } | null,
          connect(to: never) { source.to = to; return to; },
          start(_: number, at: number, length: number) { started.push({ at, length, rate: source.playbackRate.value, place: source.to?.kind === 'panner' ? [source.to.positionX.value, source.to.positionZ.value] : null }); },
        };
        return source;
      },
    };
    return { context, started, listener };
  };
  const ears: Ears = { position: [1, 2, 3], forward: [0, 0, -1], up: [0, 1, 0] };
  const feet = (x: number, y: number) => [x, 0, -y] as const;

  it('plays them only once turned on and while the film plays, from where their maker is, as fast as it plays', async () => {
    const { context, started, listener } = fakeContext();
    const sounds = replaySounds(replayOf('Gravity Hammer', [[700, 0]]), sheet, new ArrayBuffer(4), () => context as unknown as AudioContext);
    sounds.at(695, 1, ears, null, feet);
    sounds.at(701, 1, ears, null, feet);
    expect(started).toEqual([]);

    expect(await sounds.on(true)).toBeTrue();
    sounds.at(695, 1, ears, null, feet);
    sounds.at(701, 0, ears, null, feet);
    expect(started).toEqual([]);
    sounds.at(695, 0.5, ears, null, feet);
    sounds.at(701, 0.5, ears, null, feet);

    expect(started).toHaveSize(2);
    expect(started[1]).toEqual({ at: 2, length: 0.3, rate: 0.5, place: [jasmine.any(Number), jasmine.any(Number)] as never });
    expect(started[1].place![0]).toBeCloseTo(-10 + 20 * 101 / 1200, 3);
    expect([listener.positionX.value, listener.forwardZ.value, listener.upY.value]).toEqual([1, -1, 1]);
    // Through her own eyes they are at the ears
    sounds.at(695, 1, ears, 0, feet);
    sounds.at(701, 1, ears, 0, feet);
    expect(started[3].place).toBeNull();
    expect(await sounds.on(false)).toBeFalse();
    expect(context.suspend).toHaveBeenCalledTimes(1);
    await sounds.dispose();
    expect(context.close).toHaveBeenCalledTimes(1);
  });
});
