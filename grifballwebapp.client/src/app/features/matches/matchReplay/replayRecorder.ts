import { InjectionToken } from '@angular/core';

/** A recording under way. */
export interface Recording {
  /** Ends it: the video, empty when nothing was drawn. */
  stop(): Promise<Blob>;
}

/** Records what is drawn on a canvas as a video, in the browser. */
export interface CanvasRecorder {
  /** Whether this browser can. */
  readonly able: boolean;
  /** Starts; throws when the browser refuses after all. `ended` is told when it is over, also when the browser ends it itself. */
  start(canvas: HTMLCanvasElement, ended: () => void): Recording;
}

/** The kinds of video asked for, the best first: MP4 opens everywhere, WebM is what older browsers make. */
export const videoTypes = ['video/mp4;codecs=avc1.640033', 'video/mp4', 'video/webm;codecs=vp9', 'video/webm;codecs=vp8', 'video/webm'] as const;
/** Pictures a second, and bits a second: a court full of thin lines and fast Spartans needs them. */
const pictures = 60;
const bits = 20_000_000;

/** The kinds of video this browser says it records, the best first. */
export function videoTypesOf(recorder: Pick<typeof MediaRecorder, 'isTypeSupported'> | undefined = globalThis.MediaRecorder): string[] {
  return videoTypes.filter(type => recorder?.isTypeSupported(type));
}

/** A file's ending for a kind of video. */
export const endingOf = (type: string): string => (type.startsWith('video/mp4') ? 'mp4' : 'webm');

/** Starts a recorder of the best kind that does start: a browser may refuse one it said it records. Throws when it refuses them all. */
function startOf(stream: MediaStream, types: readonly string[], listen: (recorder: MediaRecorder) => void): MediaRecorder {
  let refused: unknown = new Error('No kind of video to record');
  for (const mimeType of types) {
    try {
      const recorder = new MediaRecorder(stream, { mimeType, videoBitsPerSecond: bits });
      recorder.start(1000);
      listen(recorder);
      return recorder;
    } catch (error) {
      refused = error;
    }
  }
  throw refused;
}

/** The browser's own recorder. */
export function browserRecorder(): CanvasRecorder {
  const types = videoTypesOf();
  return {
    able: types.length > 0 && typeof HTMLCanvasElement !== 'undefined' && 'captureStream' in HTMLCanvasElement.prototype,
    start(canvas, ended) {
      const stream = canvas.captureStream(pictures), parts: Blob[] = [];
      const letGo = () => { for (const track of stream.getTracks()) track.stop(); };
      let recorder: MediaRecorder;
      try {
        recorder = startOf(stream, types, started => {
          started.addEventListener('dataavailable', ({ data }) => { if (data.size > 0) parts.push(data); });
          started.addEventListener('stop', ended);
        });
      } catch (error) {
        letGo();
        throw error;
      }
      return {
        stop: () => new Promise(resolve => {
          const done = () => {
            letGo();
            resolve(new Blob(parts, { type: recorder.mimeType || 'video/webm' }));
          };
          // The browser may have ended it itself
          if (recorder.state === 'inactive') {
            done();
            return;
          }
          recorder.addEventListener('stop', done, { once: true });
          recorder.stop();
        }),
      };
    },
  };
}

export const CANVAS_RECORDER = new InjectionToken<CanvasRecorder>('CANVAS_RECORDER', { providedIn: 'root', factory: browserRecorder });

/** Hands the visitor a file. */
export type FileSaver = (file: Blob, name: string) => void;
export const FILE_SAVER = new InjectionToken<FileSaver>('FILE_SAVER', {
  providedIn: 'root',
  factory: () => (file, name) => {
    const link = document.createElement('a');
    link.href = URL.createObjectURL(file);
    link.download = name;
    link.click();
    // The browser reads it after the click: let go of a little later
    setTimeout(() => URL.revokeObjectURL(link.href), 60_000);
  },
});
