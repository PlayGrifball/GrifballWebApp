import { ComponentFixture, TestBed } from '@angular/core/testing';
import { CameraShot, Triple } from './replayCamera';
import { longestClip, ReplayClips } from './replayClips';
import { ReplayClipsComponent } from './replayClips.component';
import { ReplayPlayback } from './replayPlayback';
import { samplePlayback } from './replayPlayback.testing';
import { CANVAS_RECORDER, FILE_SAVER } from './replayRecorder';

describe('ReplayClipsComponent', () => {
  let fixture: ComponentFixture<ReplayClipsComponent>;
  let clips: ReplayClips;
  let playback: ReplayPlayback;
  let sample: ReturnType<typeof samplePlayback>;
  /** Where the visitor has the camera. */
  let here: CameraShot;
  let film: jasmine.Spy;
  let drawUnseen: jasmine.Spy;
  /** Who is told of each picture of the 3D view; null for nobody. */
  let drawn: (() => void) | null;
  const onDrawn = (told: (() => void) | null) => { drawn = told; };
  let start: jasmine.Spy;
  let ended: jasmine.Spy;
  let save: jasmine.Spy;
  let video: Blob;
  const canvas = document.createElement('canvas');

  const element = () => fixture.nativeElement as HTMLElement;
  const names = () => [...element().querySelectorAll('button')].map(b => b.getAttribute('aria-label') ?? b.textContent?.trim());
  const update = async () => { fixture.detectChanges(); await fixture.whenStable(); fixture.detectChanges(); };
  const click = async (name: string) => {
    [...element().querySelectorAll('button')].find(b => (b.getAttribute('aria-label') ?? b.textContent?.trim()) === name)!.click();
    await update();
  };
  const goTo = async (tick: number) => { playback.tick.set(tick); await update(); };
  /** Sets a point at a moment, the camera at a place. */
  const point = async (tick: number, position: Triple) => {
    here = { position, target: [position[0], position[1], position[2] + 1] };
    await goTo(tick);
    await click('Set camera point');
  };

  const make = async (able = true) => {
    TestBed.configureTestingModule({
      imports: [ReplayClipsComponent],
      providers: [...sample.providers, { provide: CANVAS_RECORDER, useValue: { able, start } }, { provide: FILE_SAVER, useValue: save }],
    });
    fixture = TestBed.createComponent(ReplayClipsComponent);
    clips = TestBed.inject(ReplayClips);
    playback = TestBed.inject(ReplayPlayback);
    clips.stage.set({ scene: { shot: () => here, film, drawUnseen, onDrawn }, canvas });
    // The view's own canvas, but where a test asks for more
    playback.clipHud.set(false);
    await update();
  };

  beforeEach(() => {
    // The film moves only when a test moves it
    spyOn(window, 'requestAnimationFrame').and.returnValue(0);
    sample = samplePlayback();
    video = new Blob(['video'], { type: 'video/mp4' });
    ended = jasmine.createSpy('stop').and.callFake(async () => video);
    film = jasmine.createSpy('film');
    drawUnseen = jasmine.createSpy('drawUnseen');
    drawn = null;
    start = jasmine.createSpy('start').and.callFake(() => ({ stop: ended }));
    save = jasmine.createSpy('save');
  });

  it('records what is watched from here on, until it is stopped, and saves it', async () => {
    await make();
    await goTo(660);
    await click('Record');
    expect(start).toHaveBeenCalledOnceWith(canvas, jasmine.any(Function), null);
    expect(playback.playing()).toBeTrue();
    expect(names()).toEqual(['Stop and save the video']);
    await goTo(720);
    expect(film).not.toHaveBeenCalled();
    await click('Stop and save the video');
    expect(save).toHaveBeenCalledOnceWith(video, 'grifball 0-01.mp4');
    expect([playback.playing(), playback.says()]).toEqual([false, 'Video saved']);
    // Scrolled off the screen it was drawn on all the same
    expect(drawUnseen.calls.allArgs()).toEqual([[true], [false]]);
  });

  it('records a copy of the view with the score, the kills and the medals on it, unless that is turned off', async () => {
    await make();
    await click('Score, kills and medals');
    const view = document.createElement('canvas');
    [view.width, view.height] = [320, 180];
    const ctx = view.getContext('2d')!;
    ctx.fillStyle = '#0000ff';
    ctx.fillRect(0, 0, 320, 180);
    clips.stage.set({ scene: { shot: () => here, film, drawUnseen, onDrawn }, canvas: view });
    await goTo(660);
    await click('Record');
    const copy = start.calls.mostRecent().args[0] as HTMLCanvasElement;
    expect(copy).not.toBe(view);
    expect([copy.width, copy.height]).toEqual([320, 180]);
    drawn!();
    const at = (x: number, y: number) => [...copy.getContext('2d')!.getImageData(x, y, 1, 1).data];
    expect(at(160, 150)).toEqual([0, 0, 255, 255]);
    // The clock's glass over the blue
    expect(at(160, 11)[2]).toBeLessThan(200);
    await click('Stop and save the video');
    expect(drawn).toBeNull();
    expect(save).toHaveBeenCalledTimes(1);
  });

  it('glides through the points as it records, and ends at the last', async () => {
    await make();
    await point(900, [10, 1, 0]);
    expect(names()).toContain('Record');
    await point(600, [0, 1, 0]);
    expect(names()).toEqual(['Set camera point', 'Preview', 'Record the camera path', 'Names and rings', 'Score, kills and medals', 'Go to camera point 1, at 0:00', 'Remove camera point 1', 'Go to camera point 2, at 0:05', 'Remove camera point 2', 'Remove all']);
    await goTo(1000);
    await click('Record the camera path');
    expect([playback.tick(), playback.camera()]).toEqual([600, 'free']);
    await goTo(750);
    expect(film.calls.mostRecent().args[0].position[0]).toBeCloseTo(5, 6);
    await goTo(900);
    await update();
    expect(film.calls.mostRecent().args).toEqual([null]);
    expect(save).toHaveBeenCalledOnceWith(video, 'grifball 0-00.mp4');
    expect(clips.doing()).toBe('nothing');
  });

  it('shows the way without recording, until it is stopped or another camera is picked', async () => {
    await make();
    await point(600, [0, 1, 0]);
    await point(900, [10, 1, 0]);
    await click('Preview');
    expect(names()).toEqual(['Stop the preview']);
    await click('Stop the preview');
    expect(film.calls.mostRecent().args).toEqual([null]);
    await click('Preview');
    playback.camera.set('top');
    await update();
    expect(clips.doing()).toBe('nothing');
    expect([start, save].map(spy => spy.calls.count())).toEqual([0, 0]);
  });

  it('goes back to a point, and lets go of points', async () => {
    await make();
    await point(600, [0, 1, 0]);
    await point(900, [10, 1, 0]);
    await click('Go to camera point 1, at 0:00');
    expect([playback.tick(), playback.camera(), playback.playing()]).toEqual([600, 'free', false]);
    expect(film.calls.allArgs()).toEqual([[clips.points()[0].shot], [null]]);
    await click('Remove camera point 1');
    expect(clips.points().map(({ tick }) => tick)).toEqual([900]);
    await click('Remove all');
    expect(names()).toEqual(['Set camera point', 'Record', 'Names and rings', 'Score, kills and medals']);
    await click('Names and rings');
    expect(playback.names()).toBeFalse();
  });

  it('saves what there is when the visitor pauses, the view goes, or it has gone on for long', async () => {
    await make();
    const record = async () => { clips.stage.set({ scene: { shot: () => here, film, drawUnseen, onDrawn }, canvas }); await update(); await click('Record'); };
    await record();
    playback.playing.set(false);
    await update();
    expect(save).toHaveBeenCalledTimes(1);
    await record();
    clips.stage.set(null);
    await update();
    expect(save).toHaveBeenCalledTimes(2);
    const later = spyOn(window, 'setTimeout').and.callThrough();
    await record();
    const [stop] = later.calls.allArgs().find(([, after]) => after === longestClip)!;
    (stop as () => void)();
    await update();
    expect(save).toHaveBeenCalledTimes(3);
    expect(playback.says()).toContain('three minutes');
  });

  it('keeps the keyboard\'s focus in the player, whatever is pressed', async () => {
    await make();
    document.body.append(element());
    await point(600, [0, 1, 0]);
    await point(900, [10, 1, 0]);
    for (const name of ['Preview', 'Stop the preview', 'Record the camera path', 'Stop and save the video', 'Remove camera point 1', 'Remove all']) {
      [...element().querySelectorAll('button')].find(b => (b.getAttribute('aria-label') ?? b.textContent?.trim()) === name)!.focus();
      await click(name);
      expect(element().contains(document.activeElement)).withContext(name).toBeTrue();
    }
    element().remove();
  });

  it('is not ended by the one before it, which tells of its end late', async () => {
    await make();
    clips.record();
    const before = start.calls.mostRecent().args[1] as () => void;
    void clips.stop();
    clips.record();
    before();
    expect(clips.doing()).toBe('recording');
  });

  it('saves what there is when the browser ends it, or the tab is hidden', async () => {
    await make();
    await click('Record');
    start.calls.mostRecent().args[1]();
    await update();
    expect([clips.doing(), save.calls.count()]).toEqual(['nothing', 1]);
    await click('Record');
    const hidden = spyOnProperty(document, 'hidden').and.returnValue(false);
    document.dispatchEvent(new Event('visibilitychange'));
    expect(clips.doing()).toBe('recording');
    hidden.and.returnValue(true);
    document.dispatchEvent(new Event('visibilitychange'));
    await update();
    expect([clips.doing(), save.calls.count()]).toEqual(['nothing', 2]);
  });

  it('saves what there is when the page is left', async () => {
    await make();
    await click('Record');
    TestBed.resetTestingModule();
    await Promise.resolve();
    expect(ended).toHaveBeenCalledTimes(1);
  });

  it('lets go of the points when another match is loaded', async () => {
    await make();
    await point(600, [0, 1, 0]);
    sample.replay.set({ ...sample.replay()! });
    await update();
    expect(clips.points()).toEqual([]);
  });

  it('says so when nothing came of it, and when the browser refuses', async () => {
    await make();
    video = new Blob();
    await click('Record');
    await click('Stop and save the video');
    expect(playback.says()).toBe('Nothing was recorded');
    start.and.throwError('refused');
    await click('Record');
    expect([playback.says(), clips.doing(), save.calls.count()]).toEqual(['This browser could not record the video', 'nothing', 0]);
  });

  it('does nothing without a 3D view, or at the film\'s end', async () => {
    await make();
    await goTo(playback.replay()!.end);
    await click('Record');
    expect(clips.doing()).toBe('nothing');
    expect(playback.says()).toContain('go back');
    clips.stage.set(null);
    await goTo(600);
    await click('Record');
    await click('Set camera point');
    expect([clips.doing(), clips.points().length, start.calls.count()]).toEqual(['nothing', 0, 0]);
  });

  it('still has the camera path in a browser that cannot record', async () => {
    await make(false);
    await point(600, [0, 1, 0]);
    await point(900, [10, 1, 0]);
    expect(names()).toContain('Preview');
    expect(names().some(name => name?.startsWith('Record'))).toBeFalse();
    expect(element().textContent).toContain('This browser cannot record a video.');
  });
});
