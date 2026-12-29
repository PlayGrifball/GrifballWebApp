/** Recordings that are all unpacked already, each known by its number. */
export const fakeRecordings = () => ({ ask: jasmine.createSpy('ask'), ready: (number: number) => ({ number }) as unknown as AudioBuffer });

/** A browser's sound, as far as the replay uses it, and what was started on it (`at`: the recording's number). */
export function fakeContext() {
  const started: { at: number, length: number, rate: number, place: number[] | null, when: number, loud: number | undefined }[] = [];
  const panners: { rolloffFactor: number }[] = [];
  const gains: { gain: { value: number } }[] = [];
  const value = () => ({ value: 0 });
  const listener = { positionX: value(), positionY: value(), positionZ: value(), forwardX: value(), forwardY: value(), forwardZ: value(), upX: value(), upY: value(), upZ: value() };
  const does = (name: string) => jasmine.createSpy(name).and.resolveTo();
  const connect = <T>(to: T): T => to;
  const stream = { getAudioTracks: () => [] } as unknown as MediaStream;
  const heard = { stream }, silence = { offset: { value: 1 }, connect: jasmine.createSpy('connect'), start: jasmine.createSpy('start') };
  const context = {
    listener, stream, destination: {}, resume: does('resume'), suspend: does('suspend'), close: does('close'),
    currentTime: 0,
    createGain: () => {
      const made = { kind: 'gain', gain: value(), connect };
      gains.push(made);
      return made;
    },
    createDynamicsCompressor: () => ({ threshold: value(), knee: value(), ratio: value(), attack: value(), connect }), createMediaStreamDestination: () => heard, createConstantSource: () => silence,
    createMediaElementSource: jasmine.createSpy('createMediaElementSource').and.returnValue({ connect }),
    decodeAudioData: jasmine.createSpy('decodeAudioData').and.resolveTo({ duration: 0.5, number: 0 }),
    createPanner: () => {
      const panner = { kind: 'panner', positionX: value(), positionY: value(), positionZ: value(), rolloffFactor: 1, connect };
      panners.push(panner);
      return panner;
    },
    createBufferSource: () => {
      const source = {
        playbackRate: value(), buffer: null as { number: number } | null, to: null as { kind?: string, positionX: { value: number }, positionZ: { value: number } } | null,
        connect(to: never) { source.to = to; return to; },
        start(when: number, _: number, length: number) { started.push({ at: source.buffer!.number, length, when, loud: gains.at(-1)?.gain.value, rate: source.playbackRate.value, place: source.to?.kind === 'panner' ? [source.to.positionX.value, source.to.positionZ.value] : null }); },
      };
      return source;
    },
  };
  return { context, heard, silence, started, panners, gains, browser: context as unknown as AudioContext };
}

const SHEET = { sounds: { events: { hammerSwing: [[[0, 0.5]]] }, mix: { hammerSwing: [{ db: 0 }] }, recordings: [[0, 4]] } };

/** A file of sounds as the render service makes it: a GLB with no scene. */
export function soundsFile(extras: unknown = SHEET, recording = [7, 8, 9, 10], bufferViews: unknown = [{ byteLength: 4 }]): ArrayBuffer {
  const json = new TextEncoder().encode(JSON.stringify({ asset: { version: '2.0' }, bufferViews, extras }));
  const padded = Math.ceil(json.length / 4) * 4;
  const file = new Uint8Array(28 + padded + recording.length).fill(0x20), view = new DataView(file.buffer);
  [0x46546c67, 2, file.length, padded, 0x4e4f534a].forEach((n, i) => view.setUint32(i * 4, n, true));
  file.set(json, 20);
  view.setUint32(20 + padded, recording.length, true);
  view.setUint32(24 + padded, 0x004e4942, true);
  file.set(recording, 28 + padded);
  return file.buffer;
}
