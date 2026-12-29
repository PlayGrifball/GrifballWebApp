import { readReplay } from './replayFile';
import { sampleReplayFile } from './replayFile.testing';
import { medalsAt, readMedals } from './replayMedals';
import { medalsFile } from './replayMedals.testing';
import { soundsFile } from './replaySounds.testing';

describe('replayMedals', () => {
  const replayOf = (medals: number[][]) => readReplay(sampleReplayFile({ medals }));

  it('has the watched player\'s medals for two and a half seconds, the newest first, five at most', () => {
    const replay = replayOf([[700, 0, 0], [730, 0, 1], [740, 1, 9]]);
    const shown = (tick: number) => medalsAt(replay, 0, tick).map(m => m.medal);
    expect([699, 700, 729, 735, 849, 850, 879, 880].map(shown)).toEqual([[], [0], [0], [1, 0], [1, 0], [1], [1], []]);
    expect(medalsAt(replay, 1, 745).map(m => m.key)).toEqual(['740-9']);
    const many = replayOf([1, 2, 3, 4, 5, 6].map(medal => [700 + medal, 0, medal]));
    expect(medalsAt(many, 0, 710).map(m => m.medal)).toEqual([6, 5, 4, 3, 2]);
  });

  it('comes from above in a quarter of a second, stands, and flickers out', () => {
    const replay = replayOf([[600, 0, 0]]);
    const at = (seconds: number) => medalsAt(replay, 0, 600 + seconds * 60)[0].pose;
    expect([at(0).down, at(0).drop, at(0).icon.opacity, at(0).icon.scale]).toEqual([-80, -300, 0, 1.7]);
    expect(at(0.1).drop).toBeGreaterThan(-300);
    expect(at(0.1).shine.width).toBeGreaterThan(0);
    for (const seconds of [0.25, 1, 1.49]) {
      const { down, drop, icon, name } = at(seconds);
      expect([down, drop]).toEqual([0, 0]);
      expect([icon.opacity, icon.scale, name.opacity, name.scale]).toEqual([1, 1.3, 1, 1]);
    }
    expect(at(1.5 + 1 / 3).icon.opacity).toBeCloseTo(0.4, 1);
    expect(at(2.45).icon.opacity).toBeLessThan(0.15);
    expect(at(2.45).name.opacity).toBe(0);
    expect([at(0).shine.from, at(1).shine.from]).toEqual([0, 1]);
  });

  it('is moved down a line by the next', () => {
    const replay = replayOf([[700, 0, 0], [760, 0, 1]]);
    const down = (tick: number) => medalsAt(replay, 0, tick).map(m => m.pose.down);
    expect(down(760)).toEqual([-80, 0]);
    expect(down(790)).toEqual([0, 89]);
  });

  it('reads the render service\'s file, and nothing from another', async () => {
    const read = readMedals(medalsFile())!;
    expect(read.sheet.list.map(m => m?.name)).toEqual(['Double Kill', 'Triple Kill', undefined]);
    expect([read.picture.type, ...new Uint8Array(await read.picture.arrayBuffer())]).toEqual(['image/webp', 1, 2, 3, 4]);
    expect(readMedals(soundsFile())).toBeNull();
    expect(readMedals(new ArrayBuffer(4))).toBeNull();
  });
});
