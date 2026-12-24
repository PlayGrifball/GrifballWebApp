import * as THREE from 'three';
import { jointsOf } from './replayFall';
import { fallFrom, fallJoints, FallStart } from './replayRagdoll';
import { skeleton } from './replaySkeleton.testing';

const joint = (name: typeof fallJoints[number]) => fallJoints.indexOf(name);
const standing = jointsOf(THREE, skeleton())!;
const joints = fallJoints.length;

describe('fallFrom', () => {
  const start = (speed: [number, number, number] = [0, 0, 0], over: Partial<FallStart> = {}): FallStart => ({
    at: standing, going: Float64Array.from({ length: joints * 3 }, (_, i) => speed[i % 3]), dropped: null, floor: 0, walls: [-20, -20, 20, 20], ...over,
  });
  const place = (points: ArrayLike<number>, i: number) => [points[i * 3], points[i * 3 + 1], points[i * 3 + 2]];
  const between = (points: ArrayLike<number>, a: number, b: number) => Math.hypot(...place(points, a).map((v, axis) => v - points[b * 3 + axis]));
  const lowest = (points: ArrayLike<number>) => Math.min(...Array.from({ length: joints }, (_, i) => points[i * 3 + 1]));

  it('begins as the player stood, and lies on the floor soon after', () => {
    const fall = fallFrom(start());

    expect([...fall.at(0)]).toEqual([...Float32Array.from(standing)]);
    const down = fall.at(2);
    expect(down[joint('b_pelvis') * 3 + 1]).toBeLessThan(0.45);
    expect(down[joint('b_head') * 3 + 1]).toBeLessThan(0.45);
    // Nothing threw it: it is down where it stood
    expect(Math.hypot(down[0], down[2])).toBeLessThan(1);
    expect(lowest(down)).toBeGreaterThan(0);
  });

  it('is the same at a moment however it is got to', () => {
    const played = fallFrom(start([8, 3, -4]));
    for (let tick = 0; tick <= 150; tick++) played.at(tick / 60);
    const [late, early] = [[...played.at(1.5)], [...played.at(0.4)]];

    // Jumped into the middle, and scrubbed backward
    const jumped = fallFrom(start([8, 3, -4]));
    expect([...jumped.at(1.5)]).toEqual(late);
    expect([...jumped.at(0.4)]).toEqual(early);
    // Between two steps, between their places
    const [a, half, b] = [0.4, 0.4 + 0.5 / 120, 0.4 + 1 / 120].map(seconds => jumped.at(seconds)[0]);
    expect(half).toBeCloseTo((a + b) / 2, 4);
  });

  it('keeps its bones their length, thrown hard as it is', () => {
    const fall = fallFrom(start([16, 4, 0]));
    for (const seconds of [0.1, 0.4, 0.8, 1.2, 2, 4])
      for (const [a, b] of [['b_l_thigh', 'b_l_calf'], ['b_r_calf', 'b_r_foot'], ['b_l_upperarm', 'b_l_forearm'], ['b_pelvis', 'b_neck0']] as const) {
        const length = between(standing, joint(a), joint(b));
        expect(Math.abs(between(fall.at(seconds), joint(a), joint(b)) - length)).withContext(`${a} at ${seconds} s`).toBeLessThan(length * 0.12);
      }
  });

  it('flies the way it is thrown and slides to a stop', () => {
    const fall = fallFrom(start([12, 3, 0]));
    const far = (seconds: number) => fall.at(seconds)[0];

    expect(far(0.3)).toBeGreaterThan(3);
    expect(far(4)).toBeGreaterThan(6);
    expect(far(4)).toBeLessThan(19);
    expect(Math.abs(far(4) - far(3.8))).toBeLessThan(0.01);
  });

  it('stays inside the walls and over the floor, no joint through either', () => {
    const fall = fallFrom(start([18, 5, 9], { walls: [-3, -3, 3, 2] }));
    for (let seconds = 0; seconds < 4; seconds += 0.05) {
      const now = fall.at(seconds);
      for (let i = 0; i < joints; i++) {
        const [x, y, z] = place(now, i);
        expect(y).withContext(`${fallJoints[i]} at ${seconds.toFixed(2)} s`).toBeGreaterThan(0);
        expect(Math.abs(x)).toBeLessThan(3);
        expect(z).toBeLessThan(2);
      }
    }
  });

  it('lies still at last without trembling, and costs nothing more', () => {
    const fall = fallFrom(start([6, 2, 0]));
    const end = [...fall.at(5)];
    const steps = fall.steps;

    expect([...fall.at(9)]).toEqual(end);
    expect([...fall.at(60)]).toEqual(end);
    expect(fall.steps).toBe(steps);
    expect(steps).toBeLessThanOrEqual(720);
    const before = fall.at(4.8);
    end.forEach((value, i) => expect(Math.abs(value - before[i])).toBeLessThan(0.02));
  });

  it('bends knees forward only', () => {
    // Pushed at the front of the knees
    const going = new Float64Array(joints * 3);
    going[joint('b_l_calf') * 3] = going[joint('b_r_calf') * 3] = -8;
    const fall = fallFrom(start([0, 0, 0], { going }));
    for (const seconds of [0.05, 0.1, 0.2, 0.4]) {
      const now = fall.at(seconds);
      const [hip, knee, ankle] = (['b_l_thigh', 'b_l_calf', 'b_l_foot'] as const).map(name => new THREE.Vector3(...place(now, joint(name))));
      const right = new THREE.Vector3(...place(now, joint('b_r_thigh'))).sub(hip);
      const ahead = right.clone().cross(ankle.clone().sub(hip)).normalize();
      expect(knee.sub(hip.add(ankle).multiplyScalar(0.5)).dot(ahead)).withContext(`${seconds} s`).toBeGreaterThan(-0.05);
    }
  });

  it('lets what the hand held fall beside it, in one piece', () => {
    const hand = place(standing, joint('b_r_hand'));
    const points = [hand[0] + 1, hand[1], hand[2], hand[0] - 0.4, hand[1], hand[2], hand[0] + 0.3, hand[1] + 0.2, hand[2]];
    const fall = fallFrom(start([4, 1, 0], { dropped: { points, thick: [0.08, 0.08, 0.08] } }));
    const end = fall.at(4);

    expect(end).toHaveSize((joints + 3) * 3);
    expect(between(end, joints, joints + 1)).toBeCloseTo(1.4, 1);
    for (let i = joints; i < joints + 3; i++) expect(end[i * 3 + 1]).toBeGreaterThan(0.05);
    expect(end[joints * 3 + 1]).toBeLessThan(0.4);
  });
});
