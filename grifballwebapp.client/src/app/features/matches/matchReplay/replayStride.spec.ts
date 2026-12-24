import * as THREE from 'three';
import { ClipFacts } from './replayAnimation';
import { ReplayLife } from './replayFile';
import { motionTrack } from './replayMotion';
import { placeOf, skeleton } from './replaySkeleton.testing';
import { Footfall, footfallsOf, lowerTurn, standAt, standOf, strideTrack } from './replayStride';

const facts = new Map<string, ClipFacts>([
  ['combat:hammer:idle', { duration: 5, speed: 0, replacement: false }],
  ['combat:hammer:locomote_walk_front', { duration: 1, speed: 3, replacement: false }],
  ['combat:hammer:locomote_run_front', { duration: 0.8, speed: 6, replacement: false }],
]);
const falls = new Map<string, Footfall>([
  ['combat:hammer:idle', { middle: 0, left: [0.4, 0.3], right: [-0.2, -0.3], stands: 1 }],
  ['combat:hammer:locomote_walk_front', { middle: 0.2, left: [0, 0.15], right: [0, -0.15], stands: 0.4 }],
  ['combat:hammer:locomote_run_front', { middle: 0.1, left: [0.1, 0.1], right: [0.1, -0.1], stands: 0.25 }],
]);
/** A life in meters, going along +x at a speed that may change, facing that way. */
const running = (speed: (second: number) => number, seconds = 3): ReplayLife => {
  const t = Float64Array.from({ length: seconds * 20 + 1 }, (_, i) => i * 3);
  const x = new Float64Array(t.length);
  for (let i = 1; i < t.length; i++) x[i] = x[i - 1] + speed(t[i] / 60) / 20;
  const none = new Float64Array(t.length);
  return { player: 0, t, x, y: none, z: null, yaw: none, pitch: null, walked: none, above: none };
};
const track = (life: ReplayLife) => motionTrack(life, 60, 1);

describe('strideTrack', () => {
  it('strides as often as the clips that play cover the ground', () => {
    const cycles = strideTrack(track(running(() => 6)), 60, 'hammer', facts);

    // 6 m/s in strides of 4.8 m
    expect(cycles[40] - cycles[20]).toBeCloseTo(1.25, 2);
  });

  it('shortens the stride of whoever goes slower than a walk, and never lets legs whirl', () => {
    const slow = strideTrack(track(running(() => 1)), 60, 'hammer', facts);
    const thrown = strideTrack(track(running(() => 40)), 60, 'hammer', facts);

    // A third of the way from standing to a whole stride: steps three times as often as whole strides would be
    expect(slow[40] - slow[20]).toBeCloseTo(1, 2);
    expect(thrown[40] - thrown[20]).toBeCloseTo(2.6, 6);
    expect(strideTrack(track(running(() => 6)), 60, 'hammer', new Map())[40]).toBe(0);
  });
});

describe('standAt', () => {
  const path = track(running(s => 6 + 2 * Math.sin(3 * s)));
  const cycles = strideTrack(path, 60, 'hammer', facts);
  const stand = (foot: 'left' | 'right', tick: number, of = falls) => standAt(foot, path, cycles, tick, 60, 1, 'hammer', facts, of);

  it('keeps each foot on one spot of the court for as long as it stands, whichever moment is asked first', () => {
    const spots = { left: new Set<string>(), right: new Set<string>() };
    for (let tick = 150; tick >= 30; tick--)
      for (const foot of ['left', 'right'] as const) {
        const now = stand(foot, tick)!;
        if (now.hold === 1) spots[foot].add(`${now.x.toFixed(6)},${now.y.toFixed(6)}`);
      }

    // About 12 m at 4.8 m a stride
    for (const foot of [spots.left, spots.right]) expect(foot.size).toBeGreaterThanOrEqual(2);
    for (const foot of [spots.left, spots.right]) expect(foot.size).toBeLessThanOrEqual(4);
    // To their own side, between a run's and a walk's width
    for (const [side, foot] of [[1, spots.left], [-1, spots.right]] as const)
      for (const spot of foot) {
        expect(side * Number(spot.split(',')[1])).toBeGreaterThan(0.099);
        expect(side * Number(spot.split(',')[1])).toBeLessThan(0.151);
      }
  });

  it('holds one foot while the other swings', () => {
    let both = 0;
    for (let tick = 30; tick < 150; tick++) if (stand('left', tick)!.hold > 0.99 && stand('right', tick)!.hold > 0.99) both++;
    expect(both).toBe(0);
  });

  it('lifts the foot of a small step, which the standing mixed into it would leave on the floor', () => {
    const slow = track(running(() => 1.4));
    const steps = strideTrack(slow, 60, 'hammer', facts);
    const lifts = Array.from({ length: 60 }, (_, i) => standAt('left', slow, steps, 60 + i, 60, 1, 'hammer', facts, falls)!);

    expect(Math.max(...lifts.map(now => now.lift))).toBeGreaterThan(0.05);
    expect(lifts.filter(now => now.hold === 1).every(now => now.lift === 0)).toBeTrue();
    expect(stand('left', 90)!.lift).toBeLessThan(0.001);
  });

  it('says nothing past the ends of a life, or for clips whose footfalls are not known', () => {
    expect(stand('left', 90, new Map())).toBeNull();
    const still = track(running(() => 0));
    expect(standAt('right', still, strideTrack(still, 60, 'hammer', facts), 60, 60, 1, 'hammer', facts, falls)).toBeNull();
  });
});

describe('footfallsOf', () => {
  it('finds when each foot stands and where, from a clip on the file\'s own skeleton', () => {
    const model = skeleton();
    // A walk of a second: the left foot's leg down and back through the first half, the right's through the second
    const times = Array.from({ length: 9 }, (_, i) => i / 8);
    const swings = (offset: number) => times.flatMap(time => {
      const at = (time + offset) % 1;
      // On the floor for the first half, from ahead to behind, then lifted by the knee
      return new THREE.Quaternion().setFromAxisAngle(new THREE.Vector3(0, 1, 0), at < 0.5 ? 0 : 0.9 * Math.sin((at - 0.5) * 2 * Math.PI)).toArray();
    });
    const clip = new THREE.AnimationClip('combat:hammer:locomote_walk_front', 1, [
      new THREE.QuaternionKeyframeTrack('b_l_calf.quaternion', times, swings(0)),
      new THREE.QuaternionKeyframeTrack('b_r_calf.quaternion', times, swings(0.5)),
    ]);
    const clips = new Map([[clip.name, clip], ['combat:hammer:idle', new THREE.AnimationClip('combat:hammer:idle', 5, [])], ['combat:hammer:ready', clip]]);

    const found = footfallsOf(THREE, model, clips, facts);

    expect([...found.keys()].sort((a, b) => a.localeCompare(b))).toEqual(['combat:hammer:idle', 'combat:hammer:locomote_walk_front']);
    const walk = found.get('combat:hammer:locomote_walk_front')!;
    expect(walk.middle).toBeCloseTo(0.25, 1);
    expect(walk.left[1]).toBeCloseTo(0.045 * 3.048, 3);
    expect(walk.right[1]).toBeCloseTo(-0.045 * 3.048, 3);
    expect(walk.stands).toBeGreaterThan(0.45);
    // The skeleton is given back as it was
    expect(placeOf(model, 'b_l_toe').y).toBeCloseTo(placeOf(skeleton(), 'b_l_toe').y, 6);
    expect(footfallsOf(THREE, new THREE.Group(), clips, facts).size).toBe(0);
  });

  it('takes a stand that runs over the end of its clip as one', () => {
    const { middle, length } = standOf([0, 0, 1, 1, 1, 1, 0, 0]);
    expect(length).toBe(0.5);
    expect(middle).toBeCloseTo(7.5 / 8, 6);
    const always = standOf([0, 0, 0, 0]);
    expect([always.middle, always.length]).toEqual([1.5 / 4, 1]);
  });
});

describe('lowerTurn', () => {
  it('turns a sprinter\'s hips the way they go, as far as hips turn', () => {
    expect(lowerTurn(1, 30)).toBeCloseTo(Math.PI / 6, 9);
    expect(lowerTurn(0.5, -30)).toBeCloseTo(-Math.PI / 12, 9);
    expect(lowerTurn(1, 170)).toBeCloseTo((50 * Math.PI) / 180, 9);
    expect(lowerTurn(0, 30)).toBe(0);
  });
});
