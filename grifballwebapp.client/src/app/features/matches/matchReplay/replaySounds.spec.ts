import { momentsAt, readReplay } from './replayFile';
import { sampleReplayFile } from './replayFile.testing';
import { toScene } from './replayScene';
import { Cue, cuesBetween, cuesOf, Ears, readSounds, recordingsOf, replaySounds, SoundSheet } from './replaySounds';
import { fakeContext, soundsFile } from './replaySounds.testing';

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

  it('has jumps, thrusts and landings', () => {
    const file = sampleReplayFile({ weapons: [], actions: { jump: [[700, 0]], melee: [], thrust: [[800, 0]], sprint: [] } });
    // Up three and a half feet and down again, in 24 ticks
    file.lives[0] = { player: 0, t: [600, 100, 6, 6, 6, 6, 500], x: [0, 0, 0, 0, 0, 0, 0], y: [0, 0, 0, 0, 0, 0, 0], z: [9500, 0, 40, 30, -30, -40, 0] };
    const sounds = heard(cuesOf(readReplay(file))).filter(c => c[1] === 0);
    expect(sounds).toEqual([[700, 0, 'jump'], [724, 0, 'land'], [800, 0, 'thrust']]);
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

  it('reads the render service\'s file, and nothing from another', () => {
    const read = readSounds(soundsFile())!;
    expect(read.sheet.events).toEqual({ hammerSwing: [[[0, 0.5]]] });
    expect([...new Uint8Array(read.recording)]).toEqual([7, 8, 9, 10]);
    expect(readSounds(soundsFile({}))).toBeNull();
    expect(readSounds(new ArrayBuffer(8))).toBeNull();
    expect(readSounds(new ArrayBuffer(64))).toBeNull();
    expect(readSounds(soundsFile().slice(0, 100))).toBeNull();
  });

  const none = () => null;
  const ears: Ears = { position: [1, 2, 3], forward: [0, 0, -1], up: [0, 1, 0] };

  it('has a step for each time a foot comes down, a walk\'s or a run\'s, and none for a leap in their count', () => {
    const { started, browser } = fakeContext();
    const steps: SoundSheet = { events: { stepWalk: [[[1, 0.1]]], stepRun: [[[2, 0.1]]] } };
    const sounds = replaySounds(replayOf('Gravity Hammer', []), steps, browser, {} as AudioBuffer, {} as AudioNode);
    let taken: number | null = 4;
    const at = (tick: number, now: number | null, speed = 1) => { taken = now; sounds.at(tick, speed, ears, null, player => (player === 0 ? taken : null), none); };
    at(700, 4);
    at(702, 4);
    expect(started).toEqual([]);
    // She walks a foot a second
    at(704, 5);
    expect(started.map(s => s.at)).toEqual([1]);
    at(706, 40);
    at(708, null);
    at(710, 41);
    at(712, 42, 0);
    at(690, 43);
    expect(started).toHaveSize(1);
  });

  it('plays them while the film plays, from where their maker is, as fast as it plays', () => {
    const { context: { listener }, started, browser } = fakeContext();
    const replay = replayOf('Gravity Hammer', [[700, 0]]);
    const sounds = replaySounds(replay, sheet, browser, {} as AudioBuffer, {} as AudioNode);
    sounds.at(701, 1, ears, null, none, none);
    sounds.at(695, 1, ears, null, none, none);
    sounds.at(701, 0, ears, null, none, none);
    expect(started).toEqual([]);
    sounds.at(695, 0.5, ears, null, none, none);
    sounds.at(701, 0.5, ears, null, none, none);

    expect(started).toHaveSize(2);
    expect([started[1].at, started[1].length, started[1].rate]).toEqual([2, 0.3, 0.5]);
    const ana = momentsAt(replay, 701).find(m => m.player.id === 0)!;
    const [x, , z] = toScene(replay, ana.x, ana.y, ana.z, true);
    expect(started[1].place).toEqual([x, z]);
    expect([listener.positionX.value, listener.forwardZ.value, listener.upY.value]).toEqual([1, -1, 1]);
    // Through her own eyes they are at the ears
    sounds.at(695, 1, ears, 0, none, none);
    sounds.at(701, 1, ears, 0, none, none);
    expect(started[3].place).toBeNull();
  });

  it('has a body fall as it comes down, where it does, through the dead one\'s eyes too, and once', () => {
    const { started, browser } = fakeContext();
    const sounds = replaySounds(replayOf('Gravity Hammer', []), { events: { bodyFall: [[[3, 0.4]]] } }, browser, {} as AudioBuffer, {} as AudioNode);
    const at = (tick: number, place: readonly [number, number, number] | null) => sounds.at(tick, 1, ears, 1, none, player => (player === 1 ? place : null));
    at(1200, null);
    at(1230, null);
    expect(started).toEqual([]);
    at(1262, [4, 0.3, -2]);
    at(1264, [4, 0.2, -2]);
    expect(started.map(s => [s.at, s.place])).toEqual([[3, [4, -2]]]);
    // Alive again, and jumped to where another body lies already
    at(1500, null);
    at(1800, [1, 0.2, 1]);
    expect(started).toHaveSize(1);
  });
});
