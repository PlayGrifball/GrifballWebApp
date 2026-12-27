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
  /** Starts, with what is heard when there is `sound`; throws when the browser refuses after all. `ended` is told when it is over, also when the browser ends it itself. */
  start(canvas: HTMLCanvasElement, ended: () => void, sound?: MediaStream | null): Recording;
}

/** The kinds of video asked for, the best first: MP4 opens everywhere, WebM is what older browsers make. */
export const videoTypes = ['video/mp4;codecs=avc1.640033', 'video/mp4', 'video/webm;codecs=vp9', 'video/webm;codecs=vp8', 'video/webm'] as const;
/** The kind asked for first when there is sound: the one every player plays. */
export const videoTypeWithSound = 'video/mp4;codecs=avc1.640033,mp4a.40.2';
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
function startOf(stream: MediaStream, types: readonly string[], listen: (recorder: MediaRecorder, type: string) => void): MediaRecorder {
  let refused: unknown = new Error('No kind of video to record');
  for (const mimeType of types) {
    try {
      const recorder = new MediaRecorder(stream, { mimeType, videoBitsPerSecond: bits });
      recorder.start(1000);
      listen(recorder, mimeType);
      return recorder;
    } catch (error) {
      refused = error;
    }
  }
  throw refused;
}

/** Records a stream with the first of these kinds that gives a video. One that fails before it gave any is taken off the list, and the next has its turn. */
function record(stream: MediaStream, types: string[], ended: () => void): Recording {
  const parts: Blob[] = [];
  let asked = false;
  const listen = (recorder: MediaRecorder, type: string) => {
    recorder.addEventListener('dataavailable', ({ data }) => { if (data.size > 0) parts.push(data); });
    recorder.addEventListener('stop', () => {
      if (asked) return;
      if (parts.length === 0) {
        types.splice(types.indexOf(type), 1);
        try {
          now = startOf(stream, types, listen);
          return;
        } catch {
          // None is left: it is over
        }
      }
      ended();
    });
  };
  let now = startOf(stream, types, listen);
  return {
    stop: () => new Promise(resolve => {
      asked = true;
      const done = () => {
        letGo(stream);
        resolve(new Blob(parts, { type: now.mimeType || 'video/webm' }));
      };
      // The browser may have ended it itself
      if (now.state === 'inactive') {
        done();
        return;
      }
      now.addEventListener('stop', done, { once: true });
      now.stop();
    }),
  };
}

const letGo = (stream: MediaStream) => { for (const track of stream.getTracks()) track.stop(); };

/** The browser's own recorder. */
export function browserRecorder(): CanvasRecorder {
  const types = videoTypesOf();
  const withSound = [...(globalThis.MediaRecorder?.isTypeSupported(videoTypeWithSound) ? [videoTypeWithSound] : []), ...types];
  return {
    able: types.length > 0 && typeof HTMLCanvasElement !== 'undefined' && 'captureStream' in HTMLCanvasElement.prototype,
    start(canvas, ended, sound) {
      const stream = canvas.captureStream(pictures);
      // Copies: the recording's end stops its tracks, and the replay sounds on
      const heard = sound?.getAudioTracks() ?? [];
      for (const track of heard) stream.addTrack(track.clone());
      try {
        return record(stream, heard.length > 0 ? withSound : types, ended);
      } catch (error) {
        letGo(stream);
        throw error;
      }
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
