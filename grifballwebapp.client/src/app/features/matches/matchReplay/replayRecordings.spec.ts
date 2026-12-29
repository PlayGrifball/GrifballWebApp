import { Recordings } from './replayRecordings';

describe('Recordings', () => {
  const file = new Uint8Array([1, 2, 3, 4, 5, 6]).buffer;
  let now: number;
  let unpack: jasmine.Spy;
  /** Three recordings, each so many seconds long. */
  const three = (seconds: number) => {
    now = 0;
    unpack = jasmine.createSpy('unpack').and.callFake(async (piece: ArrayBuffer) => ({ duration: seconds, bytes: [...new Uint8Array(piece)] }));
    return new Recordings(file, [[0, 1], [1, 2], [3, 3]], unpack, () => now);
  };
  const settle = () => new Promise(resolve => setTimeout(resolve));

  it('unpacks a recording once, when it is asked for', async () => {
    const recordings = three(1);
    expect(recordings.ready(1)).toBeNull();
    recordings.ask(1);
    recordings.ask(9);
    expect(recordings.seconds()).toBe(0);
    await settle();
    expect(recordings.ready(1)).toEqual({ duration: 1, bytes: [2, 3] } as unknown as AudioBuffer);
    expect(recordings.ready(9)).toBeNull();
    expect(unpack).toHaveBeenCalledTimes(1);
    expect(recordings.seconds()).toBe(1);
  });

  it('lets go of those not asked for the longest when there are too many, but of none of the last seconds', async () => {
    const recordings = three(45);
    recordings.ask(0);
    now = 1;
    recordings.ask(1);
    now = 2;
    recordings.ask(0);
    await settle();
    now = 2.5;
    recordings.ask(2);
    await settle();
    expect(recordings.seconds()).toBe(135);
    now = 11;
    const other = new Recordings(file, [[0, 1], [1, 2], [3, 3]], unpack, () => now);
    for (const number of [0, 1]) other.ask(number);
    await settle();
    now = 12;
    other.ask(0);
    now = 20;
    other.ask(2);
    await settle();
    expect([0, 1, 2].map(number => other.ready(number) !== null)).toEqual([true, false, true]);
  });

  it('asks again for one that could not be unpacked', async () => {
    const recordings = three(1);
    unpack.and.returnValues(Promise.reject(new Error('torn')), Promise.resolve({ duration: 1 }));
    recordings.ask(0);
    await settle();
    expect(recordings.ready(0)).toBeNull();
    await settle();
    expect(recordings.ready(0)).not.toBeNull();
  });
});
