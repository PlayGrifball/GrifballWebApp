import { TestBed } from '@angular/core/testing';
import { browserRecorder, endingOf, FILE_SAVER, videoTypesOf } from './replayRecorder';

describe('videoTypesOf', () => {
  it('has the kinds the browser records, the best first, and none where it records nothing', () => {
    expect(videoTypesOf({ isTypeSupported: () => true })[0]).toBe('video/mp4;codecs=avc1.640033');
    expect(videoTypesOf({ isTypeSupported: type => type.startsWith('video/webm') })).toEqual(['video/webm;codecs=vp9', 'video/webm;codecs=vp8', 'video/webm']);
    expect(videoTypesOf({ isTypeSupported: () => false })).toEqual([]);
  });

  it('has the file\'s ending', () => {
    expect(['video/mp4;codecs=avc1.640033', 'video/webm;codecs=vp9'].map(endingOf)).toEqual(['mp4', 'webm']);
  });
});

describe('browserRecorder', () => {
  /** A browser's recorder that is told what to do by the test. */
  class FakeMediaRecorder extends EventTarget {
    static readonly made: FakeMediaRecorder[] = [];
    /** The kinds it says it records, and those it then refuses: on being made, or on its start. */
    static readonly browser = { says: 'video/webm', refusesMade: 'none', refusesStart: 'none' };
    static isTypeSupported(type: string): boolean { return type.startsWith(FakeMediaRecorder.browser.says); }
    state = 'inactive';
    mimeType = 'video/webm;codecs=vp9';
    constructor(readonly stream: MediaStream, readonly options: MediaRecorderOptions) {
      super();
      if (options.mimeType?.startsWith(FakeMediaRecorder.browser.refusesMade)) throw new Error('refused');
      FakeMediaRecorder.made.push(this);
    }
    start(): void {
      if (this.options.mimeType?.startsWith(FakeMediaRecorder.browser.refusesStart)) throw new Error('refused');
      this.state = 'recording';
    }
    stop(): void {
      this.state = 'inactive';
      this.gives('the end');
      this.dispatchEvent(new Event('stop'));
    }
    gives(part: string): void { this.dispatchEvent(Object.assign(new Event('dataavailable'), { data: new Blob(part ? [part] : []) })); }
  }

  const real = globalThis.MediaRecorder;
  const none = () => undefined;
  const track = { stop: jasmine.createSpy('stop') };
  const canvas = { captureStream: () => ({ getTracks: () => [track] }) } as unknown as HTMLCanvasElement;

  beforeEach(() => {
    track.stop.calls.reset();
    FakeMediaRecorder.made.length = 0;
    Object.assign(FakeMediaRecorder.browser, { says: 'video/webm', refusesMade: 'none', refusesStart: 'none' });
    globalThis.MediaRecorder = FakeMediaRecorder as unknown as typeof MediaRecorder;
  });

  afterEach(() => { globalThis.MediaRecorder = real; });

  it('puts what it was given together as one video, and lets go of the canvas', async () => {
    const recorder = browserRecorder();
    expect(recorder.able).toBeTrue();
    const recording = recorder.start(canvas, none);
    const [made] = FakeMediaRecorder.made;
    expect(made.options.mimeType).toBe('video/webm;codecs=vp9');
    made.gives('a start, ');
    made.gives('');
    const video = await recording.stop();
    expect(await video.text()).toBe('a start, the end');
    expect(video.type).toBe('video/webm;codecs=vp9');
    expect(track.stop).toHaveBeenCalledTimes(1);
  });

  it('records WebM where the browser says it records MP4 and then refuses to', async () => {
    FakeMediaRecorder.browser.says = 'video/';
    for (const refuses of ['refusesMade', 'refusesStart'] as const) {
      FakeMediaRecorder.made.length = 0;
      Object.assign(FakeMediaRecorder.browser, { refusesMade: 'none', refusesStart: 'none', [refuses]: 'video/mp4' });
      const recording = browserRecorder().start(canvas, none);
      expect(FakeMediaRecorder.made.at(-1)?.options.mimeType).withContext(refuses).toBe('video/webm;codecs=vp9');
      expect(track.stop).not.toHaveBeenCalled();
      expect(await (await recording.stop()).text()).withContext(refuses).toBe('the end');
      track.stop.calls.reset();
    }
  });

  it('goes on with WebM when MP4 fails after its start, and does not ask for that MP4 again', async () => {
    FakeMediaRecorder.browser.says = 'video/';
    const ended = jasmine.createSpy('ended'), recorder = browserRecorder();
    const recording = recorder.start(canvas, ended);
    // Both kinds of MP4 give nothing and end
    for (const type of ['video/mp4;codecs=avc1.640033', 'video/mp4']) {
      const made = FakeMediaRecorder.made.at(-1)!;
      expect(made.options.mimeType).toBe(type);
      made.state = 'inactive';
      made.dispatchEvent(new Event('stop'));
    }
    expect(FakeMediaRecorder.made.at(-1)!.options.mimeType).toBe('video/webm;codecs=vp9');
    expect(await (await recording.stop()).text()).toBe('the end');
    expect(ended).not.toHaveBeenCalled();
    recorder.start(canvas, none);
    expect(FakeMediaRecorder.made.at(-1)!.options.mimeType).toBe('video/webm;codecs=vp9');
  });

  it('records what is heard with it, as MP4 with the sound every player plays where the browser can, and stops only its own copy', async () => {
    FakeMediaRecorder.browser.says = 'video/';
    const copy = { stop: jasmine.createSpy('stop copy') }, own = { clone: () => copy, stop: jasmine.createSpy('stop own') };
    const tracks: { stop: () => void }[] = [track];
    const filmed = { captureStream: () => ({ getTracks: () => tracks, addTrack: (added: typeof copy) => tracks.push(added) }) } as unknown as HTMLCanvasElement;
    const recording = browserRecorder().start(filmed, none, { getAudioTracks: () => [own] } as unknown as MediaStream);
    expect(FakeMediaRecorder.made.at(-1)!.options.mimeType).toBe('video/mp4;codecs=avc1.640033,mp4a.40.2');
    await recording.stop();
    expect([track.stop, copy.stop, own.stop].map(spy => spy.calls.count())).toEqual([1, 1, 0]);
    browserRecorder().start(canvas, none, { getAudioTracks: () => [] } as unknown as MediaStream);
    expect(FakeMediaRecorder.made.at(-1)!.options.mimeType).toBe('video/mp4;codecs=avc1.640033');
  });

  it('is over when every kind fails after its start', async () => {
    const ended = jasmine.createSpy('ended');
    const recording = browserRecorder().start(canvas, ended);
    for (let i = 0; i < 3; i++) {
      const made = FakeMediaRecorder.made.at(-1)!;
      made.state = 'inactive';
      made.dispatchEvent(new Event('stop'));
    }
    expect([FakeMediaRecorder.made.length, ended.calls.count()]).toEqual([3, 1]);
    expect((await recording.stop()).size).toBe(0);
  });

  it('lets go of the canvas when the browser refuses every kind', () => {
    FakeMediaRecorder.browser.refusesStart = 'video/';
    expect(() => browserRecorder().start(canvas, none)).toThrowError('refused');
    expect(track.stop).toHaveBeenCalledTimes(1);
  });

  it('gives what there is when the browser ended it itself', async () => {
    const ended = jasmine.createSpy('ended');
    const recording = browserRecorder().start(canvas, ended);
    const [made] = FakeMediaRecorder.made;
    made.gives('some');
    made.state = 'inactive';
    made.dispatchEvent(new Event('stop'));
    expect(ended).toHaveBeenCalledTimes(1);
    expect(await (await recording.stop()).text()).toBe('some');
  });
});

describe('FILE_SAVER', () => {
  it('has the browser download the file under its name', () => {
    let link: HTMLAnchorElement | undefined;
    spyOn(HTMLAnchorElement.prototype, 'click').and.callFake(function (this: HTMLAnchorElement) { link = this; });
    TestBed.inject(FILE_SAVER)(new Blob(['x']), 'grifball 1-02.mp4');
    expect(link?.download).toBe('grifball 1-02.mp4');
    expect(link?.href).toMatch(/^blob:/);
  });
});
