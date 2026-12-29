import { TestBed } from '@angular/core/testing';
import { MatchReplayStore } from './matchReplay.store';
import { readReplay } from './replayFile';
import { sampleReplayFile } from './replayFile.testing';
import { AUDIO_CONTEXT, AUDIO_ELEMENT, earsOf, ReplayHearing } from './replayHearing';
import { ReplayPlayback } from './replayPlayback';
import { THEATER_STORAGE_KEY } from './replayPreferences';
import { fakeContext, soundsFile } from './replaySounds.testing';

describe('ReplayHearing', () => {
  let playback: ReplayPlayback;
  let hearing: ReplayHearing;
  let browser: ReturnType<typeof fakeContext>;
  let makes: jasmine.Spy;
  let sounds: jasmine.Spy;
  const element = { paused: false, loop: false, pause: jasmine.createSpy('pause') } as unknown as HTMLAudioElement;
  const scene = { shot: () => ({ position: [0, 5, 10] as [number, number, number], target: [0, 5, 0] as [number, number, number] }), steps: () => null, down: () => null };

  beforeEach(() => {
    localStorage.removeItem(THEATER_STORAGE_KEY);
    // The film moves only when a test moves it
    spyOn(window, 'requestAnimationFrame').and.returnValue(0);
    browser = fakeContext();
    makes = jasmine.createSpy('make').and.returnValue(browser.browser);
    sounds = jasmine.createSpy('sounds').and.callFake(async () => new Blob([soundsFile()]));
    const replay = readReplay(sampleReplayFile({ weapons: [{ tick: 600, player: 0, weapon: 'Gravity Hammer' }], actions: { jump: [], melee: [[700, 0]], thrust: [], sprint: [] } }));
    TestBed.configureTestingModule({
      providers: [ReplayPlayback, ReplayHearing, { provide: MatchReplayStore, useValue: { replay: () => replay, sounds } }, { provide: AUDIO_CONTEXT, useValue: makes }, { provide: AUDIO_ELEMENT, useValue: () => element }],
    });
    playback = TestBed.inject(ReplayPlayback);
    hearing = TestBed.inject(ReplayHearing);
    playback.view.set('theater');
  });

  afterEach(() => localStorage.removeItem(THEATER_STORAGE_KEY));

  const settle = async () => {
    for (let i = 0; i < 4; i++) {
      TestBed.tick();
      await new Promise(resolve => setTimeout(resolve));
    }
  };
  /** Waits for a file being read. */
  const until = async (done: () => boolean) => { while (!done()) await settle(); };
  const goTo = (tick: number) => { playback.tick.set(tick); TestBed.tick(); };
  /** The film goes over Ana's swing. */
  const swing = () => { goTo(695); goTo(701); };

  it('asks for nothing until the sound is on and there is a 3D view', async () => {
    hearing.scene.set(scene);
    await settle();
    expect([makes, sounds].map(spy => spy.calls.count())).toEqual([0, 0]);
    expect(hearing.stream()).toBeNull();
    hearing.scene.set(null);
    playback.run('sound');
    await settle();
    expect([makes, sounds].map(spy => spy.calls.count())).toEqual([0, 0]);
    hearing.scene.set(scene);
    await settle();
    expect([makes, sounds].map(spy => spy.calls.count())).toEqual([1, 1]);
  });

  it('sounds while the film plays, not while it is run through, and gives a clip what is heard', async () => {
    hearing.scene.set(scene);
    playback.run('sound');
    expect(playback.says()).toBe('Sound on');
    await until(() => hearing.stream() !== null);
    expect(hearing.stream()).toBe(browser.context.stream);
    swing();
    expect(browser.started).toEqual([]);
    // (asked for as the film stood there, and unpacked since)
    await settle();
    playback.playing.set(true);
    swing();
    expect(browser.started.map(s => [s.length, s.rate, s.place === null])).toEqual([[0.5, 1, false]]);
    playback.scanning.set(1);
    swing();
    expect(browser.started).toHaveSize(1);
    playback.scanning.set(0);
    playback.select(0);
    playback.camera.set('first');
    playback.speed.set(0.5);
    swing();
    expect(browser.started.map(s => [s.length, s.rate, s.place === null])[1]).toEqual([0.5, 0.5, true]);
  });

  it('gives a clip its silences too: without them its sounds come too early', async () => {
    hearing.scene.set(scene);
    playback.run('sound');
    await settle();
    expect(browser.silence.connect).toHaveBeenCalledOnceWith(browser.heard);
    expect(browser.silence.offset.value).toBe(0);
    expect(browser.silence.start).toHaveBeenCalledTimes(1);
  });

  it('is silent once turned off, and loads nothing again when turned on', async () => {
    hearing.scene.set(scene);
    playback.run('sound');
    await until(() => hearing.stream() !== null);
    playback.playing.set(true);
    playback.run('sound');
    await settle();
    expect(browser.context.suspend).toHaveBeenCalledTimes(1);
    swing();
    expect([browser.started.length, hearing.stream()]).toEqual([0, null]);
    playback.run('sound');
    await settle();
    expect([makes, sounds].map(spy => spy.calls.count())).toEqual([1, 1]);
    TestBed.resetTestingModule();
    expect(browser.context.close).toHaveBeenCalledTimes(1);
  });

  it('asks the browser again when the film is played: it may let a page sound only then', async () => {
    hearing.scene.set(scene);
    playback.run('sound');
    await settle();
    browser.context.resume.calls.reset();
    playback.playing.set(true);
    await settle();
    expect(browser.context.resume).toHaveBeenCalledTimes(1);
  });

  it('does not mind a browser that refuses, as it does once the page is left', async () => {
    const refused = jasmine.createSpy('refused');
    window.addEventListener('unhandledrejection', refused);
    for (const asked of [browser.context.resume, browser.context.suspend, browser.context.close]) asked.and.rejectWith(new Error('AudioContext is closed'));
    hearing.scene.set(scene);
    playback.run('sound');
    await settle();
    playback.run('sound');
    await settle();
    TestBed.resetTestingModule();
    await new Promise(resolve => setTimeout(resolve));
    window.removeEventListener('unhandledrejection', refused);
    expect(refused).not.toHaveBeenCalled();
  });

  it('has the music when the file has it, silent as long as none is due, and lets go of it with the page', async () => {
    const [made, gone] = [spyOn(URL, 'createObjectURL').and.returnValue('blob:music'), spyOn(URL, 'revokeObjectURL')];
    const both = { sounds: { events: { hammerSwing: [[[0, 0.5]]] }, mix: {}, recordings: [[0, 4]], music: { seconds: 3 } } };
    sounds.and.callFake(async () => new Blob([soundsFile(both, [7, 8, 9, 10, 5, 6, 0, 0], [{ byteLength: 4 }, { byteOffset: 4, byteLength: 2 }])]));
    hearing.scene.set(scene);
    playback.run('sound');
    await until(() => hearing.stream() !== null);
    expect(browser.context.createMediaElementSource).toHaveBeenCalledOnceWith(element);
    expect(made).toHaveBeenCalledTimes(1);
    playback.playing.set(true);
    swing();
    expect(element.pause).toHaveBeenCalled();
    TestBed.resetTestingModule();
    expect(gone).toHaveBeenCalledOnceWith('blob:music');
  });

  it('says so when there is nothing to hear', async () => {
    hearing.scene.set(scene);
    sounds.and.resolveTo(null);
    playback.run('sound');
    await until(() => playback.says() === 'The sounds are not here yet');
    playback.run('sound');
    await settle();
    sounds.and.resolveTo({ arrayBuffer: () => Promise.reject(new Error('gone')) } as unknown as Blob);
    playback.run('sound');
    await until(() => playback.says() === 'The sounds could not be read');
    expect(hearing.stream()).toBeNull();
  });

  it('says so in a browser without sound', async () => {
    makes.and.throwError('none');
    hearing.scene.set(scene);
    playback.run('sound');
    await settle();
    expect(playback.says()).toBe('This browser plays no sound here');
    expect(sounds).not.toHaveBeenCalled();
  });
});

describe('earsOf', () => {
  it('faces as the camera looks, and has another way up when it looks straight down', () => {
    expect(earsOf({ position: [0, 5, 10], target: [0, 5, 0] })).toEqual({ position: [0, 5, 10], forward: [0, 0, -1], up: [0, 1, 0] });
    expect(earsOf({ position: [0, 9, 0], target: [0, 0, 0] })).toEqual({ position: [0, 9, 0], forward: [0, -1, 0], up: [0, 0, -1] });
  });
});
