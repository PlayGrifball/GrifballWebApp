import { Triple } from './replayCamera';
import { ClipPoint, pointsApart, shotAt, withPoint } from './replayClipPath';

/** A point at a place, looking along +z. */
const at = (tick: number, position: Triple): ClipPoint => ({ tick, shot: { position, target: [position[0], position[1], position[2] + 5] } });

describe('withPoint', () => {
  it('keeps the points in the film\'s order, whichever was set first', () => {
    const [late, early] = [at(600, [0, 0, 0]), at(60, [1, 0, 0])];
    expect(withPoint([late], early)).toEqual([early, late]);
  });

  it('puts a point in the place of one at nearly the same moment', () => {
    const [first, second, third] = [at(100, [0, 0, 0]), at(100 + pointsApart - 1, [1, 0, 0]), at(105 + pointsApart, [2, 0, 0])];
    expect(withPoint([first], second)).toEqual([second]);
    expect(withPoint([second], third)).toEqual([second, third]);
  });
});

describe('shotAt', () => {
  it('has no place without points, and stands at the only one', () => {
    expect(shotAt([], 10)).toBeNull();
    const only = at(100, [1, 2, 3]);
    expect([0, 100, 200].map(tick => shotAt([only], tick))).toEqual([only.shot, only.shot, only.shot]);
  });

  it('stands at the first point before it and at the last after it', () => {
    const points = [at(100, [0, 0, 0]), at(200, [10, 0, 0])];
    expect(shotAt(points, 50)).toBe(points[0].shot);
    expect(shotAt(points, 250)).toBe(points[1].shot);
  });

  it('goes straight and evenly between two points', () => {
    const points = [at(100, [0, 2, 0]), at(200, [10, 2, 0])];
    for (const [tick, x] of [[125, 2.5], [150, 5], [175, 7.5]]) {
      const { position, target } = shotAt(points, tick)!;
      expect(position[0]).toBeCloseTo(x, 6);
      expect(position[1]).toBeCloseTo(2, 6);
      expect(target[2] - position[2]).toBeCloseTo(1, 6);
    }
  });

  it('passes through a point in the middle without a jolt', () => {
    const points = [at(0, [0, 0, 0]), at(100, [10, 0, 0]), at(200, [10, 0, 10])];
    const place = (tick: number) => shotAt(points, tick)!.position;
    expect(place(100)).toEqual([10, 0, 0]);
    const [before, after] = [0, 2].map(k => [(place(100)[k] - place(99.9)[k]) / 0.1, (place(100.1)[k] - place(100)[k]) / 0.1]);
    expect(before[0]).toBeCloseTo(before[1], 2);
    expect(after[0]).toBeCloseTo(after[1], 2);
  });

  it('stands still between two points at one place, and never goes under the lower of two', () => {
    const points = [at(0, [0, 10, 0]), at(100, [0, 0.5, 0]), at(200, [0, 0.5, 0]), at(300, [0, 4, 0])];
    for (let tick = 100; tick <= 200; tick += 10) expect(shotAt(points, tick)!.position[1]).withContext(`${tick}`).toBeCloseTo(0.5, 9);
    for (let tick = 0; tick <= 300; tick += 5) expect(shotAt(points, tick)!.position[1]).withContext(`${tick}`).toBeGreaterThanOrEqual(0.5 - 1e-9);
  });

  it('turns evenly past what is between two points that look opposite ways, the short way round', () => {
    const looking = (tick: number, target: Triple): ClipPoint => ({ tick, shot: { position: [0, 0, 0], target } });
    const points = [looking(0, [1, -0.2, 0.1]), looking(100, [-1, -0.2, 0.1])];
    let last = shotAt(points, 0)!.target, before = Math.atan2(last[0], last[2]);
    for (let tick = 5; tick <= 100; tick += 5) {
      last = shotAt(points, tick)!.target;
      const turn = Math.atan2(last[0], last[2]);
      expect(Math.abs(turn - before)).withContext(`${tick}`).toBeLessThan(0.2);
      expect(last[1]).withContext(`${tick}`).toBeGreaterThan(-0.25);
      before = turn;
    }
    // Across straight behind: from nearly there to just past it, not all the way back round
    const behind = shotAt([looking(0, [0.1, 0, -1]), looking(100, [-0.1, 0, -1])], 50)!.target;
    expect(behind[2]).toBeCloseTo(-1, 6);
  });

  it('keeps the turn of the others at a point that looks straight down', () => {
    const down: ClipPoint = { tick: 0, shot: { position: [0, 9, 0], target: [0, 0, 0] } };
    const [x, , z] = shotAt([down, { tick: 100, shot: { position: [0, 9, 0], target: [5, 9, 0] } }], 50)!.target;
    expect(x).toBeGreaterThan(0.5);
    expect(z).toBeCloseTo(0, 9);
  });

  it('sees as much as its points do, and what lies between', () => {
    const seeing = (tick: number, view: number): ClipPoint => ({ tick, shot: { position: [0, 0, 0], target: [0, 0, 1], view } });
    expect(shotAt([seeing(0, 50), seeing(100, 80)], 50)!.view).toBeCloseTo(65, 6);
    expect(shotAt([at(0, [0, 0, 0]), at(100, [1, 0, 0])], 50)!.view).toBeUndefined();
  });

  it('turns from one way of looking to the other', () => {
    const points: ClipPoint[] = [{ tick: 0, shot: { position: [0, 0, 0], target: [0, 0, 8] } }, { tick: 100, shot: { position: [0, 0, 0], target: [3, 0, 0] } }];
    const [x, y, z] = shotAt(points, 50)!.target;
    expect([x, y]).toEqual([jasmine.any(Number), 0]);
    expect(x).toBeCloseTo(z, 6);
  });
});
