import * as THREE from 'three';
import { ClipLayer } from './replayAnimation';
import { ReplayLife } from './replayFile';
import { BodyPlan, Posing } from './replayMover';
import { PoseFacts, poseLibrary, readPoses, spartanPoser } from './replayPoser';
import { poseOf } from './replayPoses';
import { skeleton } from './replaySkeleton.testing';

const radians = Math.PI / 180;
const turned = (axis: [number, number, number], degrees: number) => new THREE.Quaternion().setFromAxisAngle(new THREE.Vector3(...axis), degrees * radians).toArray();
/** A clip that turns a bone about its own z by so many degrees, a key each thirtieth of a second. */
const turns = (name: string, bone: string, ...degrees: number[]) =>
  new THREE.AnimationClip(name, -1, [new THREE.QuaternionKeyframeTrack(`${bone}.quaternion`, degrees.map((_, i) => i / 30), degrees.flatMap(d => turned([0, 0, 1], d)))]);

describe('spartanPoser', () => {
  const library = poseLibrary();
  const base = [turns('idle', 'b_spine1', 0), turns('run', 'b_spine1', 60), turns('swing', 'b_l_upperarm', 50)];
  readPoses(library, skeleton(), new Map(base.map(clip => [clip.name, clip])), new Map());
  const names = library.bones!.names;
  const angle = (pose: { turns: Float32Array }, bone: string) => {
    const [, , z, w] = pose.turns.subarray(names.indexOf(bone) * 4, names.indexOf(bone) * 4 + 4);
    return (2 * Math.atan2(z, w)) / radians;
  };
  const layer = (clip: string, weight = 1, replacement = false): ClipLayer => ({ clip, weight, time: 0, replacement });
  /** One who stands until tick 100 and runs from then on. */
  const plan = (at = 1, layers: BodyPlan['layers'] = (_, change) => [layer(change === 0 ? 'idle' : 'run')]): BodyPlan =>
    ({ life: {} as ReplayLife, changes: [{ tick: 0, act: 'still', weapon: 'hammer' }, { tick: 100, act: 'move', weapon: 'hammer' }], at, layers });
  const posing = (over: Partial<Posing> = {}): Posing => ({
    x: 0, y: 0, layers: [], body: plan(), gains: [0, 0], moving: 1, flying: 0, direction: 0, throwing: false,
    change: { turn: 0, pitch: 0, dip: 0, floor: 0, left: null, right: null }, ...over,
  });
  const posed = (what: Posing, tick: number, from = library) => {
    const pose = poseOf(names.length);
    expect(spartanPoser(from).pose(what, 'hammer', tick, 60, pose)).toBeTrue();
    return pose;
  };

  it('lets the pose before a change die away over a fifth of a second', () => {
    const body = plan();
    expect(angle(posed(posing({ body }), 100), 'b_spine1')).toBeCloseTo(0, 1);
    const between = angle(posed(posing({ body }), 106), 'b_spine1');
    expect(between).toBeGreaterThan(20);
    expect(between).toBeLessThan(40);
    expect(angle(posed(posing({ body }), 112), 'b_spine1')).toBeCloseTo(60, 1);
    expect(angle(posed(posing({ body }), 500), 'b_spine1')).toBeCloseTo(60, 1);
  });

  it('is the same at a moment whatever was shown before', () => {
    const body = plan();
    const maker = spartanPoser(library);
    const at = (tick: number) => {
      const pose = poseOf(names.length);
      maker.pose(posing({ body }), 'hammer', tick, 60, pose);
      return angle(pose, 'b_spine1');
    };
    const first = at(105);
    at(400);
    at(101);
    expect(at(105)).toBe(first);
    expect(angle(posed(posing({ body }), 105), 'b_spine1')).toBeCloseTo(first, 6);
  });

  it('gives a change right after another what was left of the one before', () => {
    // Stands, runs at 100, stands again at 103: hardly any of the run has come by then
    const body: BodyPlan = { ...plan(2, (_, change) => [layer(change === 1 ? 'run' : 'idle')]), changes: [...plan().changes, { tick: 103, act: 'still', weapon: 'hammer' }] };
    const shown = [103, 104, 106, 115].map(tick => angle(posed(posing({ body }), tick), 'b_spine1'));
    expect(Math.abs(shown[0])).toBeLessThan(15);
    expect(Math.max(...shown.map(Math.abs))).toBeLessThan(20);
    expect(shown[3]).toBeCloseTo(0, 1);
  });

  it('mixes the clips of what they do, and gives a swing the bones it poses', () => {
    const pose = posed(posing({ body: plan(1, () => [layer('idle', 0.25), layer('absent', 0.3), layer('run', 0.75)]), layers: [layer('idle'), layer('swing', 1, true), layer('absent', 1, true)] }), 500);
    expect(angle(pose, 'b_spine1')).toBeCloseTo(45, 0);
    expect(angle(pose, 'b_l_upperarm')).toBeCloseTo(50, 1);
  });

  it('has no pose without a clip', () => {
    const pose = poseOf(names.length);
    expect(spartanPoser(poseLibrary()).pose(posing(), 'hammer', 500, 60, pose)).toBeFalse();
    expect(spartanPoser(library).pose(posing({ body: plan(1, () => [layer('absent')]) }), 'hammer', 500, 60, pose)).toBeFalse();
    // One whose clip before is not there takes the new one's at once
    expect(angle(posed(posing({ body: plan(1, (_, change) => [layer(change === 0 ? 'absent' : 'run')]) }), 101), 'b_spine1')).toBeCloseTo(60, 1);
  });

  describe('with the game\'s aims and lean', () => {
    const full = poseLibrary();
    const ways: [number, number][] = [[-50, 0], [50, 0]];
    const grid = (action: string, ...degrees: number[]) => turns(`combat:hammer:${action}`, 'b_head', ...degrees);
    const lean = turns('lean:any', 'b_neck0', 5, 10, 15, 20, 70, 80);
    const extra = [grid('aim_still_up', -50, 50), grid('aim_airborne_arc_up', 10, 10), grid('aim_locomote_run_front_up', 20, 20), grid('aim_locomote_run_left_up', 40, 40), lean];
    const facts = new Map<string, PoseFacts>(extra.map(clip => [clip.name, { adds: true, aims: clip === lean ? [[0, 0], [180, 0], [90, 0], [-90, 0], [0, 90], [0, -90]] : ways }]));
    readPoses(full, skeleton(), new Map(base.map(clip => [clip.name, clip])), new Map());
    readPoses(full, skeleton(), new Map(extra.map(clip => [clip.name, clip])), facts);

    it('turns the hips the way they run and the head back to the aim', () => {
      const pose = posed(posing({ moving: 0, change: { turn: 0.5, pitch: 0, dip: 0, floor: 0, left: null, right: null } }), 500, full);
      expect(angle(pose, 'b_pelvis') * radians).toBeCloseTo(0.5, 5);
      expect(angle(pose, 'b_head') * radians).toBeCloseTo(-0.5, 1);
      expect(spartanPoser(full).aims('hammer')).toBeTrue();
      expect(spartanPoser(full).aims('sword')).toBeFalse();
    });

    it('takes the poses for an aim of the way they go, and the air\'s in the air', () => {
      expect(angle(posed(posing({ direction: 0 }), 500, full), 'b_head')).toBeCloseTo(20, 0);
      expect(angle(posed(posing({ direction: 90 }), 500, full), 'b_head')).toBeCloseTo(40, 0);
      expect(angle(posed(posing({ direction: 45 }), 500, full), 'b_head')).toBeCloseTo(30, 0);
      // No poses were made for the way back: standing's
      expect(angle(posed(posing({ direction: 180 }), 500, full), 'b_head')).toBeCloseTo(0, 0);
      expect(angle(posed(posing({ flying: 1 }), 500, full), 'b_head')).toBeCloseTo(10, 0);
    });

    it('leans as they speed up and brake, and to the sides, but not in the air', () => {
      const leaning = (gains: [number, number], flying = 0) => angle(posed(posing({ gains, flying }), 500, full), 'b_neck0');
      expect(leaning([33, 0])).toBeCloseTo(5, 1);
      expect(leaning([-99, 0])).toBeCloseTo(10, 1);
      expect(leaning([0, 33])).toBeCloseTo(15, 1);
      expect(leaning([0, -16.5])).toBeCloseTo(10, 0);
      expect(leaning([33, -33])).toBeCloseTo(12.5, 0);
      expect(leaning([33, 0], 1)).toBeCloseTo(0, 5);
    });
  });
});
