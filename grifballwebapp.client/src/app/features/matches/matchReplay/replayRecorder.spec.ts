import { TestBed } from '@angular/core/testing';
import { browserRecorder, endingOf, FILE_SAVER, videoType } from './replayRecorder';

describe('videoType', () => {
  it('is the best kind the browser records, and none where it records nothing', () => {
    expect(videoType({ isTypeSupported: () => true })).toBe('video/mp4;codecs=avc1.640033');
    expect(videoType({ isTypeSupported: type => type.startsWith('video/webm') })).toBe('video/webm;codecs=vp9');
    expect(videoType({ isTypeSupported: () => false })).toBeNull();
  });

  it('has the file\'s ending', () => {
    expect(['video/mp4;codecs=avc1.640033', 'video/webm;codecs=vp9'].map(endingOf)).toEqual(['mp4', 'webm']);
  });
});

describe('browserRecorder', () => {
  /** A browser's recorder that is told what to do by the test. */
  class FakeMediaRecorder extends EventTarget {
    static readonly made: FakeMediaRecorder[] = [];
    static isTypeSupported(type: string): boolean { return type.startsWith('video/webm'); }
    state = 'inactive';
    mimeType = 'video/webm;codecs=vp9';
    constructor(readonly stream: MediaStream, readonly options: MediaRecorderOptions) {
      super();
      FakeMediaRecorder.made.push(this);
    }
    start(): void { this.state = 'recording'; }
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
