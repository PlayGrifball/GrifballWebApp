import * as THREE from 'three';
import { bodiesFrom, BodiesStart, Ragdoll } from './replayBodies';

/** A made-up body of a trunk (a block), an upper and a lower leg (capsules) hung under it: the knee a hinge that bends one way. */
const ragdoll: Ragdoll = {
  bodies: [
    { bone: 'b_pelvis', mass: 60, center: [0, 0.2, 0], inertia: [2, 2, 2], drag: [0, 0.5], balls: [-1, 1].flatMap(x => [-1, 1].flatMap(y => [-1, 1].map(z => [x * 0.15, 0.2 + y * 0.2, z * 0.1, 0.02] as const))) },
    { bone: 'b_thigh', mass: 20, center: [0, -0.2, 0], inertia: [0.4, 0.1, 0.4], drag: [0.05, 0.5], balls: [[0, -0.1, 0, 0.09], [0, -0.35, 0, 0.09]] },
    { bone: 'b_calf', mass: 15, center: [0, -0.2, 0], inertia: [0.4, 0.1, 0.4], drag: [0.05, 0.5], balls: [[0, -0.1, 0, 0.08], [0, -0.4, 0, 0.08]] },
  ],
  joints: [{ bone: 'b_thigh', to: 'b_pelvis', at: [0, 0, 0], along: [[0, -1, 0], [0, -1, 0]], side: [[0, 0, 1], [0, 0, 1]], twist: 10, cone: 35, plane: [-15, 30] }],
  hinges: [{ bone: 'b_calf', to: 'b_thigh', at: [0, -0.45, 0], along: [[0, -1, 0], [0, -1, 0]], side: [[0, 0, 1], [0, 0, 1]], bend: [-75, 5] }],
  pairs: [[0, 2]],
};
const standing = [0, 1, 0, 0, 0, 0, 1, 0, 1, 0, 0, 0, 0, 1, 0, 0.55, 0, 0, 0, 0, 1];
const start = (speed: [number, number, number] = [0, 0, 0], over: Partial<BodiesStart> = {}): BodiesStart =>
  ({ places: standing, going: [0, 1, 2].flatMap(() => [...speed, 0, 0, 0]), floor: 0, walls: [-20, -20, 20, 20], ...over });

const at = (now: ArrayLike<number>, part: number) => new THREE.Vector3(now[part * 7], now[part * 7 + 1], now[part * 7 + 2]);
const turn = (now: ArrayLike<number>, part: number) => new THREE.Quaternion(now[part * 7 + 3], now[part * 7 + 4], now[part * 7 + 5], now[part * 7 + 6]);
const spot = (now: ArrayLike<number>, part: number, own: readonly number[]) => new THREE.Vector3(own[0], own[1], own[2]).applyQuaternion(turn(now, part)).add(at(now, part));
/** How far the body reaches: the least of every ball's coordinate less its thickness, and the most with it. */
const reach = (now: ArrayLike<number>, axis: 'x' | 'y' | 'z') => {
  const ends = ragdoll.bodies.flatMap((body, i) => body.balls.map(ball => [spot(now, i, ball)[axis], ball[3]]));
  return [Math.min(...ends.map(([v, thick]) => v - thick)), Math.max(...ends.map(([v, thick]) => v + thick))];
};

describe('bodiesFrom', () => {
  it('begins where it was let go, falls down there and lies still without rising again', () => {
    const fall = bodiesFrom(ragdoll, start([0.4, 0, 0.2]));
    expect([...fall.at(0)]).toEqual([...Float32Array.from(standing)]);

    let lowest = 9;
    for (let seconds = 0; seconds < 5; seconds += 0.05) {
      const height = at(fall.at(seconds), 0).y;
      if (height < 0.4) lowest = Math.min(lowest, height);
      if (lowest < 1) expect(height).withContext(`${seconds} s`).toBeLessThan(lowest + 0.12);
    }
    expect(lowest).toBeLessThan(0.4);
    const { steps } = fall;
    expect([...fall.at(60)]).toEqual([...fall.at(5.9)]);
    expect(fall.steps).toBe(steps);
  });

  it('is the same at a moment however it is got to', () => {
    const played = bodiesFrom(ragdoll, start([8, 3, -4]));
    for (let tick = 0; tick <= 150; tick++) played.at(tick / 60);
    const [late, early] = [[...played.at(1.5)], [...played.at(0.405)]];

    const jumped = bodiesFrom(ragdoll, start([8, 3, -4]));
    expect([...jumped.at(1.5)]).toEqual(late);
    expect([...jumped.at(0.405)]).toEqual(early);
  });

  it('holds together and stays within its joints, thrown hard and turning over', () => {
    const fall = bodiesFrom(ragdoll, start([12, 6, 3], { going: [12, 6, 3, 5, 2, -7, 12, 6, 3, 5, 2, -7, 12, 6, 3, 5, 2, -7] }));
    for (let seconds = 0; seconds < 3; seconds += 0.1) {
      const now = fall.at(seconds);
      expect(spot(now, 0, [0, 0, 0]).distanceTo(at(now, 1))).withContext(`hip at ${seconds} s`).toBeLessThan(0.05);
      expect(spot(now, 1, [0, -0.45, 0]).distanceTo(at(now, 2))).withContext(`knee at ${seconds} s`).toBeLessThan(0.05);
      const [thigh, calf] = [1, 2].map(part => new THREE.Vector3(0, -1, 0).applyQuaternion(turn(now, part)));
      const trunk = new THREE.Vector3(0, -1, 0).applyQuaternion(turn(now, 0));
      expect(thigh.angleTo(trunk) * 180 / Math.PI).toBeLessThan(45);
      expect(thigh.angleTo(calf) * 180 / Math.PI).toBeLessThan(85);
    }
  });

  it('keeps out of the floor and the walls, and slides to a stop', () => {
    const fall = bodiesFrom(ragdoll, start([16, 4, 7], { walls: [-3, -3, 3, 2] }));
    for (let seconds = 0; seconds < 4; seconds += 0.05) {
      const now = fall.at(seconds);
      expect(reach(now, 'y')[0]).withContext(`${seconds} s`).toBeGreaterThan(-0.04);
      expect(reach(now, 'x')[1]).withContext(`${seconds} s`).toBeLessThan(3.06);
      expect(reach(now, 'z')[1]).withContext(`${seconds} s`).toBeLessThan(2.06);
    }
    expect(at(fall.at(5), 0).distanceTo(at(fall.at(4.8), 0))).toBeLessThan(0.02);
  });

  it('eases a pose past its limits, or in the floor, back without flinging the body', () => {
    // The knee bent far past what it bends, and all of it a hand's breadth into the floor
    const bent = new THREE.Quaternion().setFromAxisAngle(new THREE.Vector3(1, 0, 0), -2.2).toArray();
    const lying = new THREE.Quaternion().setFromAxisAngle(new THREE.Vector3(1, 0, 0), Math.PI / 2);
    const knee = new THREE.Vector3(0, -0.45, 0).applyQuaternion(lying);
    const places = [0, 0.06, 0, ...lying.toArray(), 0, 0.06, 0, ...lying.toArray(), knee.x, knee.y + 0.06, knee.z, ...new THREE.Quaternion(...bent).premultiply(lying).toArray()];
    const fall = bodiesFrom(ragdoll, start([0, 0, 0], { places }));
    let most = 0;
    for (let seconds = 0; seconds < 2; seconds += 0.02) most = Math.max(most, at(fall.at(seconds), 0).y);

    expect(most).toBeLessThan(0.6);
    expect(reach(fall.at(2), 'y')[0]).toBeGreaterThan(-0.04);
  });

  it('lets a part tied to nothing bounce and come to rest', () => {
    const [body] = ragdoll.bodies;
    const fall = bodiesFrom({ bodies: [{ ...body, bone: 'loose' }], joints: [], hinges: [], pairs: [] }, { ...start(), places: [0, 3, 0, 0, 0, 0, 1], going: [2, 0, 0, 1, 0, 2] });
    const heights = Array.from({ length: 100 }, (_, i) => at(fall.at(i / 25), 0).y);

    expect(Math.min(...heights)).toBeLessThan(0.4);
    expect(at(fall.at(4), 0).x).toBeGreaterThan(1);
    expect(at(fall.at(4), 0).distanceTo(at(fall.at(3.9), 0))).toBeLessThan(0.02);
  });
});
