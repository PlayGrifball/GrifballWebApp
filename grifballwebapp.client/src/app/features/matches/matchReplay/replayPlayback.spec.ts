import { TestBed } from '@angular/core/testing';
import { ownLights } from './gameOwnLight';
import { ReplayFile } from './replayFile';
import { ReplayPlayback } from './replayPlayback';
import { samplePlayback } from './replayPlayback.testing';
import { THEATER_STORAGE_KEY } from './replayPreferences';

describe('ReplayPlayback', () => {
  let sample: ReturnType<typeof samplePlayback>;
  /** Frames asked for, run by hand. */
  let frames: Map<number, FrameRequestCallback>;
  let asked: number;
  let now: number;

  const made = (overrides: Partial<ReplayFile> = {}) => {
    sample = samplePlayback(overrides);
    TestBed.configureTestingModule({ providers: sample.providers });
    const playback = TestBed.inject(ReplayPlayback);
    playback.teamNames.set(['Red Rampage', 'Blue Bombers']);
    TestBed.tick();
    return playback;
  };
  /** A frame, so many milliseconds after the last. */
  const frame = (ms: number) => {
    TestBed.tick();
    now += ms;
    const due = [...frames.values()];
    frames.clear();
    due.forEach(run => run(now));
  };

  beforeEach(() => {
    localStorage.removeItem(THEATER_STORAGE_KEY);
    jasmine.clock().install();
    frames = new Map();
    asked = 0;
    now = 1000;
    spyOn(performance, 'now').and.callFake(() => now);
    spyOn(window, 'requestAnimationFrame').and.callFake(run => { frames.set(++asked, run); return asked; });
    spyOn(window, 'cancelAnimationFrame').and.callFake(id => { frames.delete(id); });
  });
  afterEach(() => {
    jasmine.clock().uninstall();
    localStorage.removeItem(THEATER_STORAGE_KEY);
  });

  it('says what the film is doing, and runs through it both ways while asked to, whether it plays or not', () => {
    const playback = made();
    expect(playback.doing()).toBe('Paused');
    playback.togglePlay();
    expect(playback.doing()).toBe('Playing');
    frame(500);
    expect(playback.tick()).toBe(630);

    playback.scanning.set(1);
    expect(playback.doing()).toBe('Fast forward 8×');
    frame(500);
    expect(playback.tick()).toBe(870);
    playback.togglePlay();
    playback.scanning.set(-1);
    expect(playback.doing()).toBe('Rewind 8×');
    frame(5000);
    // No further than the start
    expect(playback.tick()).toBe(600);
    playback.scanning.set(0);
    TestBed.tick();
    frame(100);
    expect(playback.tick()).toBe(600);
  });

  it('goes slower and faster by the speeds there are, and stops at the last', () => {
    const playback = made();
    playback.run('play');
    playback.run('slower');
    expect([playback.speed(), playback.doing(), playback.says()]).toEqual([0.5, 'Slow motion 0.5×', 'Speed 0.5×']);
    for (let i = 0; i < 5; i++) playback.run('slower');
    expect(playback.speed()).toBe(0.25);
    for (let i = 0; i < 9; i++) playback.run('faster');
    expect([playback.speed(), playback.doing()]).toEqual([4, 'Playing 4×']);
    jasmine.clock().tick(3000);
    expect(playback.says()).toBe('');
  });

  it('steps through the picture, stopped', () => {
    const playback = made();
    playback.togglePlay();
    playback.run('stepForward');
    expect([playback.tick(), playback.playing()]).toEqual([602, false]);
    playback.run('stepBack');
    expect(playback.tick()).toBe(600);
  });

  it('goes to the goals, or to every event once asked, and remembers which', () => {
    const playback = made();
    playback.run('nextEvent');
    expect([playback.tick(), playback.says()]).toEqual([980, 'Ana scored for Red Rampage: 1–0']);
    playback.run('nextEvent');
    expect([playback.tick(), playback.says()]).toEqual([980, 'No more goals']);

    playback.run('eventChoice');
    expect(playback.says()).toBe('Events: goals and deaths');
    playback.run('nextEvent');
    expect(playback.tick()).toBe(1080);
    playback.run('previousEvent');
    playback.run('previousEvent');
    expect([playback.tick(), playback.says()]).toEqual([980, 'No earlier events']);
    expect(localStorage.getItem(THEATER_STORAGE_KEY)).toContain('"events":"all"');
    playback.run('eventChoice');
    expect(playback.eventChoice()).toBe('goals');
  });

  it('goes round the players both ways, with the camera behind whoever is next', () => {
    const playback = made();
    playback.run('nextPlayer');
    // From above there is no camera to move
    expect([playback.watched()?.player.name, playback.camera()]).toEqual(['Ana', 'orbit']);
    playback.view.set('theater');
    playback.run('nextPlayer');
    expect([playback.watched()?.player.name, playback.camera()]).toEqual(['Bo', 'third']);
    playback.hold('first');
    playback.run('nextPlayer');
    expect([playback.watched()?.player.name, playback.camera()]).toEqual(['Ana', 'first']);
    playback.run('previousPlayer');
    expect(playback.watched()?.player.name).toBe('Bo');
    playback.selected.set(null);
    playback.run('previousPlayer');
    expect(playback.watched()?.player.name).toBe('Bo');
  });

  it('goes round the cameras, and picks a player for one that stays with someone', () => {
    const playback = made();
    playback.run('nextCamera');
    playback.run('third');
    expect(playback.camera()).toBe('orbit');
    playback.view.set('3d');
    playback.tick.set(1300);
    // Bo is down: Ana it is
    playback.run('third');
    expect([playback.camera(), playback.selected(), playback.says()]).toEqual(['third', 0, 'Camera: Third person']);
    for (const camera of ['first', 'helmet', 'visor', 'orbit'] as const) {
      playback.run('nextCamera');
      expect(playback.camera()).toBe(camera);
    }
    playback.selected.set(null);
    playback.run('helmet');
    expect(playback.selected()).toBe(0);
  });

  it('turns the outlines off and on in the theater alone', () => {
    const playback = made();
    playback.run('outlines');
    expect(playback.outlines()).toBeTrue();
    playback.view.set('theater');
    playback.run('outlines');
    expect([playback.outlines(), playback.says()]).toEqual([false, 'Outlines off']);
    playback.run('outlines');
    expect(playback.says()).toBe('Outlines on');
  });

  it('lights the theater\'s court by a ready-made light, which can then be changed', () => {
    const playback = made();
    expect([playback.light(), playback.ownLight(), playback.lights()]).toEqual(['game', null, false]);
    // The game's has nothing to change
    playback.changeLight({ sun: 2 });
    expect(playback.ownLight()).toBeNull();
    playback.view.set('theater');
    expect(playback.lights()).toBeTrue();
    playback.chooseLight('night');
    playback.changeLight({ sun: 2 });
    expect(playback.ownLight()).toEqual({ ...ownLights.night, sun: 2 });
    playback.chooseLight('game');
    expect(playback.ownLight()).toBeNull();
    playback.chooseMap('none');
    expect(playback.lights()).toBeTrue();
    playback.chooseMap('plain');
    expect(playback.lights()).toBeFalse();
  });

  it('stops the film to pose a Spartan who is alive, from a camera about them, until it plays on', () => {
    const playback = made();
    playback.run('pose');
    expect(playback.posing()).toBeFalse();
    playback.view.set('theater');
    playback.tick.set(1300);
    playback.selected.set(1);
    playback.camera.set('visor');
    playback.playing.set(true);
    playback.run('pose');
    // Bo is down: Ana it is
    expect([playback.posing(), playback.playing(), playback.selected(), playback.camera()]).toEqual([true, false, 0, 'follow']);
    playback.run('play');
    playback.run('play');
    expect(playback.posing()).toBeFalse();
    playback.camera.set('free');
    playback.run('pose');
    expect([playback.posing(), playback.camera()]).toEqual([true, 'free']);
    playback.run('pose');
    expect(playback.posing()).toBeFalse();
  });

  it('leaves what is the screen\'s own to the screen, and does nothing without a replay', () => {
    const playback = made();
    expect([playback.run('play'), playback.run('help'), playback.run('fullScreen')]).toEqual([true, false, false]);
    playback.playing.set(false);
    sample.replay.set(null);
    playback.run('play');
    playback.run('nextEvent');
    playback.run('nextPlayer');
    playback.run('stepForward');
    playback.jumpTo({ kind: 'goal', tick: 900, team: 0, scorer: null, score: [1, 0] });
    expect([playback.playing(), playback.selected(), playback.says(), playback.events()]).toEqual([false, null, '', []]);
  });

  it('has nobody to watch in a film without players', () => {
    const playback = made({ players: [], lives: [], kills: [] });
    playback.hold('first');
    expect(playback.selected()).toBeNull();
  });
});
