import { momentsAt, readReplay, ReplayFile } from './replayFile';
import { sampleReplayFile } from './replayFile.testing';
import { goalsOf } from './replayGoals';
import { toScene } from './replayScene';
import { Cue, cuesBetween, cuesOf, Ears, loudness, readSounds, recordingsOf, replaySounds, SoundSheet } from './replaySounds';
import { fakeContext, fakeRecordings, soundsFile } from './replaySounds.testing';

const replayOf = (weapon: string, melee: number[][]) => readReplay(sampleReplayFile({
  weapons: [0, 1].map(player => ({ tick: 600, player, weapon })), actions: { jump: [], melee, thrust: [], sprint: [] }, score: { teams: [], rounds: [] },
}));
const heard = (cues: readonly Cue[]) => cues.map(c => [Math.round(c.tick), c.player, c.sound]);

describe('replaySounds', () => {
  const none = () => null;
  const nobody = { within: null, watched: null };
  const out = { world: {} as AudioNode, voice: {} as AudioNode };
  const ears: Ears = { position: [1, 2, 3], forward: [0, 0, -1], up: [0, 1, 0] };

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

  describe('of the mode', () => {
    /** Ana (0) and Cy (3) against Bo (1), all alive all along. */
    const played = (carries: number[][], teams: number[][], kills: ReplayFile['kills'] = []) => readReplay(sampleReplayFile({
      players: [{ id: 0, xuid: '1', name: 'Ana', team: 0 }, { id: 1, xuid: '2', name: 'Bo', team: 1 }, { id: 3, xuid: '4', name: 'Cy', team: 0 }],
      lives: [0, 1, 3].map(player => ({ player, t: [600, 1200], x: [player * 100, 0], y: [0, 0] })), kills, ball: { carries, loose: [] }, score: { teams, rounds: [] },
    }));

    it('has a goal when the ball goes in, not when the score tells of it', () => {
      // Two carried in, 126 ticks before their points; between them one that Bo threw in, and one point taken back
      const replay = played([[0, 700, 800], [1, 900, 950], [3, 1300, 1400]], [[926, 0, 1], [1200, 1, 1], [1250, 1, 0], [1526, 0, 2]]);
      expect(goalsOf(replay)).toEqual([{ tick: 800, player: 0 }, { tick: 1074, player: 1 }, { tick: 1400, player: 3 }]);
      expect(heard(cuesOf(replay))).toEqual([
        [800, 0, 'goalScored'], [800, 0, 'goalExplosion'], [1074, 1, 'goalScored'], [1074, 1, 'goalExplosion'], [1400, 3, 'goalScored'], [1400, 3, 'goalExplosion']]);
    });

    it('has none when no goal of the match tells how late its points are, or nobody had the ball', () => {
      expect(goalsOf(played([[0, 700, 800]], [[1400, 0, 1]]))).toEqual([]);
      expect(goalsOf(played([], [[1400, 0, 1]]))).toEqual([]);
      expect(goalsOf(played([[0, 700, 800]], []))).toEqual([]);
      expect(goalsOf(played([[0, 700, 800]], [[826, 0, 1], [900, 1, 1]]))).toEqual([{ tick: 800, player: 0 }]);
    });

    it('has a carrier killed with the ball in hand, by another', () => {
      const kills = [{ tick: 801, victim: 0, killer: 1 }, { tick: 930, victim: 0, killer: 1 }, { tick: 1001, victim: 1, killer: 1 }, { tick: 1101, victim: 3 }];
      expect(heard(cuesOf(played([[0, 700, 800], [0, 850, 900], [1, 950, 1000], [3, 1050, 1100]], [], kills)))).toEqual([[801, 1, 'carrierKilled']]);
    });

    it('sounds though its maker died in the same moment', () => {
      const file = sampleReplayFile({ kills: [{ tick: 1101, victim: 0, killer: 1 }, { tick: 1100, victim: 1, killer: 0 }], score: { teams: [], rounds: [] } });
      file.lives[1] = { player: 1, death: 1100, t: [600, 500], x: [100, 0], y: [100, 0] };
      const replay = readReplay(file), { started, panners, browser } = fakeContext();
      expect(heard(cuesOf(replay))).toEqual([[1101, 1, 'carrierKilled']]);
      const sounds = replaySounds(replay, { events: { carrierKilled: [[[3, 0.1]]] }, mix: {} }, browser, fakeRecordings(), out);
      sounds.at(1095, 1, ears, nobody, none, none);
      sounds.at(1103, 1, ears, nobody, none, none);
      expect(started.map(s => s.at)).toEqual([3]);
      expect(panners).toEqual([]);
    });

    it('sounds as loud from anywhere, and each team hears its own', () => {
      const { started, panners, browser } = fakeContext();
      const two: SoundSheet = { events: { goalScored: [[[1, 0.1]]], goalConceded: [[[2, 0.1]]] }, mix: {} };
      const sounds = replaySounds(played([[0, 700, 800]], [[926, 0, 1]]), two, browser, fakeRecordings(), out);
      for (const within of [null, 3, 1, 0]) {
        sounds.at(790, 1, ears, { within, watched: within }, none, none);
        sounds.at(805, 1, ears, { within, watched: within }, none, none);
      }
      expect(started.map(s => s.at)).toEqual([1, 1, 2, 1]);
      expect(panners.map(p => p.rolloffFactor)).toEqual([0, 0, 0]);
      expect(started.map(s => s.loud)).toEqual([1, 1, 1, 1]);
    });
  });

  it('has jumps, thrusts and landings', () => {
    const file = sampleReplayFile({ weapons: [], actions: { jump: [[700, 0]], melee: [], thrust: [[800, 0]], sprint: [] }, score: { teams: [], rounds: [] } });
    // Up three and a half feet and down again, in 24 ticks
    file.lives[0] = { player: 0, t: [600, 100, 6, 6, 6, 6, 500], x: [0, 0, 0, 0, 0, 0, 0], y: [0, 0, 0, 0, 0, 0, 0], z: [9500, 0, 40, 30, -30, -40, 0] };
    const sounds = heard(cuesOf(readReplay(file))).filter(c => c[1] === 0);
    expect(sounds).toEqual([[700, 0, 'jump'], [724, 0, 'land'], [800, 0, 'thrust']]);
  });

  it('is as loud as the game has it at each distance', () => {
    const layer = { db: 20, far: [[0, 0], [2, 0], [4, 1], [4, 0.5], [8, 0.1]] as [number, number][] };
    expect([0, 1, 3, 4, 6, 8, 50].map(meters => +loudness(layer, meters).toFixed(4))).toEqual([0, 0, 5, 5, 3, 1, 1]);
    expect(loudness({ db: 0 }, 99)).toBe(1);
  });

  it('does not play a layer that is too far off to hear, and has an explosion on the plate the goal was made on', () => {
    const { started, browser } = fakeContext();
    const boom: SoundSheet = { events: { goalExplosion: [[[1, 5]], [[2, 5]]] }, mix: { goalExplosion: [{ db: 0, far: [[0, 0], [10, 0], [20, 1]] }, { db: 0, far: [[0, 1], [10, 0]] }] } };
    const court = { goals: [{ team: 0, x: -100, y: 0, z: 475, radius: 5 }, { team: 1, x: 100, y: 0, z: 475, radius: 5 }], ball: null, spawns: [] };
    const sounds = replaySounds(readReplay(sampleReplayFile()), boom, browser, fakeRecordings(), out, court);
    sounds.at(1095, 1, ears, nobody, none, none);
    sounds.at(1101, 1, ears, nobody, none, none);
    expect(started.map(s => [s.at, s.loud])).toEqual([[1, 1]]);
    expect(started[0].place![0]).toBeCloseTo(30.48, 6);
  });

  it('asks for what plays soon, for either team, and for every step, and is silent for one not unpacked yet', () => {
    const { started, browser } = fakeContext(), recordings = { ask: jasmine.createSpy('ask'), ready: jasmine.createSpy('ready').and.returnValue(null) };
    const all: SoundSheet = { events: { stepRun: [[[7, 1], [8, 1]]], goalScored: [[[1, 1]]], goalConceded: [[[2, 1]]], sayGoal: [[[3, 1]]], hammerSwing: [[[4, 1]]] }, mix: {} };
    const sounds = replaySounds(readReplay(sampleReplayFile({ weapons: [], actions: { jump: [], melee: [[1500, 0]], thrust: [], sprint: [] } })), all, browser, recordings, out);
    const asked = () => { const numbers = recordings.ask.calls.allArgs().flat(); recordings.ask.calls.reset(); return numbers.sort((a, b) => a - b); };
    sounds.at(700, 0, ears, nobody, none, none);
    expect(asked()).toEqual([7, 8]);
    sounds.at(701, 0, ears, nobody, none, none);
    expect(asked()).toEqual([]);
    sounds.at(1090, 1, ears, nobody, none, none);
    expect(asked()).toEqual([1, 2, 3, 7, 8]);
    sounds.at(1102, 1, ears, nobody, none, none);
    expect(recordings.ready).toHaveBeenCalledWith(1);
    expect(started).toEqual([]);
  });

  it('has the announcer say one thing at a time, to whom it concerns', () => {
    const { context, started, browser } = fakeContext();
    const spoken = (at: number): [number, number][][] => [[[at, 1.5]]];
    const said: SoundSheet = { events: { sayGoal: spoken(1), medal0: spoken(2), sayEnemyScored: spoken(3), medal1: spoken(4), medal2: spoken(5) }, mix: { sayGoal: [{ db: 0 }] } };
    const file = sampleReplayFile({ medals: [[1101, 0, 0], [1102, 0, 1], [1103, 0, 2]] });
    const sounds = replaySounds(readReplay(file), said, browser, fakeRecordings(), out);
    const goal = (watched: number | null) => {
      started.length = 0;
      context.currentTime += 100;
      sounds.at(1095, 1, ears, { within: null, watched }, none, none);
      sounds.at(1105, 1, ears, { within: null, watched }, none, none);
      return started.map(s => [s.at, s.when - context.currentTime]);
    };
    // The third would come 3 seconds late
    expect(goal(0)).toEqual([[1, 0], [2, 1.5]]);
    expect(goal(1)).toEqual([[3, 0]]);
    expect(goal(null)).toEqual([[1, 0], [2, 1.5]]);
  });

  it('plays what lies between two frames, and nothing for a step back or a jump', () => {
    const cues: Cue[] = [10, 20, 30].map(tick => ({ tick, player: 0, sound: 'a' }));
    expect(cuesBetween(cues, 10, 20, 30).map(c => c.tick)).toEqual([20]);
    expect(cuesBetween(cues, 20, 10, 30)).toEqual([]);
    expect(cuesBetween(cues, 0, 40, 30)).toEqual([]);
  });

  const sheet: SoundSheet = {
    events: { hammerSwing: [[[0, 0.5], [1, 0.4]], [[2, 0.3]]], empty: [[]] },
    mix: { hammerSwing: [{ db: 0 }, { db: -20, late: 0.25, far: [[0, 1], [1000, 1], [1010, 0]] }], empty: [{ db: 0 }] },
  };

  it('takes one recording of each layer, the same one each time', () => {
    const cue: Cue = { tick: 700, player: 0, sound: 'hammerSwing' };
    const [first, second, ...more] = recordingsOf(sheet, cue);
    expect(more).toEqual([]);
    expect(sheet.events['hammerSwing'][0]).toContain([first.recording, first.seconds]);
    expect(second).toEqual({ recording: 2, seconds: 0.3, layer: sheet.mix['hammerSwing'][1] });
    expect(recordingsOf(sheet, cue)).toEqual([first, second]);
    expect(recordingsOf(sheet, { ...cue, sound: 'empty' })).toEqual([]);
    expect(recordingsOf(sheet, { ...cue, sound: 'unheard of' })).toEqual([]);
  });

  it('reads the render service\'s file, and nothing from another', () => {
    const read = readSounds(soundsFile())!;
    expect(read.sheet).toEqual({ events: { hammerSwing: [[[0, 0.5]]] }, mix: { hammerSwing: [{ db: 0 }] } });
    expect([...new Uint8Array(read.file)]).toEqual([7, 8, 9, 10]);
    expect(read.pieces).toEqual([[0, 4]]);
    expect(read.music).toBeNull();
    const both = readSounds(soundsFile({ sounds: { events: {}, mix: {}, recordings: [], music: { seconds: 2 } } }, [7, 8, 9, 10, 5, 6, 0, 0], [{ byteLength: 4 }, { byteOffset: 4, byteLength: 2 }]))!;
    expect([...new Uint8Array(both.file)]).toEqual([7, 8, 9, 10]);
    expect([[...new Uint8Array(both.music!.recording)], both.music!.seconds]).toEqual([[5, 6], 2]);
    expect(readSounds(soundsFile({}))).toBeNull();
    expect(readSounds(soundsFile({ sounds: { events: {} } }))).toBeNull();
    expect(readSounds(soundsFile({ sounds: { events: {}, mix: {} } }))).toBeNull();
    expect(readSounds(new ArrayBuffer(8))).toBeNull();
    expect(readSounds(new ArrayBuffer(64))).toBeNull();
    expect(readSounds(soundsFile().slice(0, 100))).toBeNull();
  });

  it('has a step for each time a foot comes down, a walk\'s or a run\'s, and none for a leap in their count', () => {
    const { started, browser } = fakeContext();
    const steps: SoundSheet = { events: { stepWalk: [[[1, 0.1]]], stepRun: [[[2, 0.1]]] }, mix: {} };
    const sounds = replaySounds(replayOf('Gravity Hammer', []), steps, browser, fakeRecordings(), out);
    let taken: number | null = 4;
    const at = (tick: number, now: number | null, speed = 1) => { taken = now; sounds.at(tick, speed, ears, nobody, player => (player === 0 ? taken : null), none); };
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
    const sounds = replaySounds(replay, sheet, browser, fakeRecordings(), out);
    sounds.at(701, 1, ears, nobody, none, none);
    sounds.at(695, 1, ears, nobody, none, none);
    sounds.at(701, 0, ears, nobody, none, none);
    expect(started).toEqual([]);
    sounds.at(695, 0.5, ears, nobody, none, none);
    sounds.at(701, 0.5, ears, nobody, none, none);

    expect(started).toHaveSize(2);
    // The game's own way with each layer: the second is 20 dB down and a quarter of a second late, twice that at half the speed
    expect([started[1].at, started[1].length, started[1].rate, started[1].when]).toEqual([2, 0.3, 0.5, 0.5]);
    expect(started.map(s => s.loud)).toEqual([1, jasmine.any(Number)]);
    expect(started[1].loud).toBeCloseTo(0.1, 6);
    const ana = momentsAt(replay, 701).find(m => m.player.id === 0)!;
    const [x, , z] = toScene(replay, ana.x, ana.y, ana.z, true);
    expect(started[1].place).toEqual([x, z]);
    expect([listener.positionX.value, listener.forwardZ.value, listener.upY.value]).toEqual([1, -1, 1]);
    // Through her own eyes they are at the ears
    sounds.at(695, 1, ears, { within: 0, watched: 0 }, none, none);
    sounds.at(701, 1, ears, { within: 0, watched: 0 }, none, none);
    expect(started[3].place).toBeNull();
  });

  it('has a body fall as it comes down, where it does, through the dead one\'s eyes too, and once', () => {
    const { started, browser } = fakeContext();
    const sounds = replaySounds(replayOf('Gravity Hammer', []), { events: { bodyFall: [[[3, 0.4]]] }, mix: {} }, browser, fakeRecordings(), out);
    const at = (tick: number, place: readonly [number, number, number] | null) => sounds.at(tick, 1, ears, { within: 1, watched: 1 }, none, player => (player === 1 ? place : null));
    at(1200, null);
    at(1250, null);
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
