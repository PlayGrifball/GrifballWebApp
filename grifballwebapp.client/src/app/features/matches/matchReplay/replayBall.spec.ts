import { Quaternion, Vector3 } from 'three';
import { ballAt, ballSpeedAt, ballTurn, readLooseBall, Turn } from './replayBall';

describe('replayBall', () => {
  // Thrown at tick 100: up over 10 ticks, down over 10 more, then it lies until something pushes it at 199
  const path = { t: [100, 10, 10, 79, 1], x: [0, 100, 100, 0, 20], y: [0, 0, 0, 0, 0], z: [20, 40, -40, 0, 0] };
  const half = Math.round(Math.SQRT1_2 * 1000);
  const turns = { t: [100, 10], q: [0, 0, 0, 1000, 0, 0, half, half] };
  const ball = (more = {}) => readLooseBall({ from: 100, at: [11, 0], path, turns, ...more }, 500, 0.05);

  it('flies between its entries and lies after the last, as after a stop between them', () => {
    const at = (tick: number) => { const { x, y, z } = ballAt(ball(), tick); return [x, y, z].map(v => +v!.toFixed(4)); };
    expect(at(100)).toEqual([0, 0, 1]);
    expect(at(105)).toEqual([2.5, 0, 2]);
    expect(at(110)).toEqual([5, 0, 3]);
    expect(at(120)).toEqual([10, 0, 1]);
    expect(at(150)).toEqual([10, 0, 1]);
    expect(at(400)).toEqual([11, 0, 1]);
    // A moment before its first entry it is where that has it
    expect(at(98)).toEqual([0, 0, 1]);
    expect(ball().to).toBe(500);
  });

  it('turns evenly, the shorter way, and keeps the last turn', () => {
    const angle = (turn: Turn | null) => 2 * Math.acos(turn![3]) * 180 / Math.PI;
    expect(angle(ballAt(ball(), 100).turn)).toBeCloseTo(0, 3);
    expect(angle(ballAt(ball(), 105).turn)).toBeCloseTo(45, 1);
    expect(angle(ballAt(ball(), 300).turn)).toBeCloseTo(90, 0);
    // The same turn told by the other of its two quaternions
    const other = ball({ turns: { t: [100, 10], q: [0, 0, 0, 1000, 0, 0, -half, -half] } });
    expect(angle(ballAt(other, 105).turn)).toBeCloseTo(45, 1);
    const still = ball({ turns: { t: [100, 10], q: [0, 0, 0, 1000, 0, 0, 0, 1000] } });
    expect(ballAt(still, 105).turn).toEqual([0, 0, 0, 1]);
    expect(ballAt(ball({ turns: undefined }), 105).turn).toBeNull();
  });

  it('turns the model so that the ball\'s forward and up are where the film has them', () => {
    // In the model's file, unturned: forward (the game's x) is the scene's -z, up its y
    const axes = (turn: Turn | null) => [new Vector3(0, 0, -1), new Vector3(0, 1, 0)].map(axis => axis.applyQuaternion(new Quaternion(...ballTurn(turn))).toArray().map(v => Math.round(v * 1000) / 1000 + 0));
    expect(axes(null)).toEqual([[0, 0, -1], [0, 1, 0]]);
    // The film's own axes: forward along its x, which is the scene's
    expect(axes([0, 0, 0, 1])).toEqual([[1, 0, 0], [0, 1, 0]]);
    // Turned a quarter about the film's up: forward along its y, the scene's -z
    expect(axes([0, 0, Math.SQRT1_2, Math.SQRT1_2])).toEqual([[0, 0, -1], [0, 1, 0]]);
    // Rolled a quarter about its forward: up along the film's -y, the scene's z
    expect(axes([Math.SQRT1_2, 0, 0, Math.SQRT1_2])).toEqual([[1, 0, 0], [0, 0, 1]]);
  });

  it('says how fast it goes', () => {
    // 5 feet along and 2 up in 10 ticks
    expect(ballSpeedAt(ball(), 104)).toBeCloseTo(Math.hypot(5, 2) / 10, 6);
    expect(ballSpeedAt(ball(), 110)).toBeCloseTo(Math.hypot(5, 2) / 10, 6);
    expect([ballSpeedAt(ball(), 150), ballSpeedAt(ball(), 300), ballSpeedAt(ball(), 90)]).toEqual([0, 0, 0]);
  });

  it('knows only where it came to rest from an older decoder', () => {
    for (const old of [ball({ path: undefined }), ball({ path: { t: [], x: [], y: [], z: [] }, turns: { t: [], q: [] } })]) {
      expect(ballAt(old, 105)).toEqual({ x: 11, y: 0, z: null, turn: null });
      expect(ballSpeedAt(old, 105)).toBeNull();
    }
    expect(ball({ to: 300 }).to).toBe(300);
  });
});
