import * as THREE from 'three';
import { Ragdoll, RagdollBody } from './replayBodies';
import { comesOffAfter, DeathLibrary, deathFor, dyingBody, DyingStart, RecordedDeath, struck } from './replayDying';
import { poseBones, poseClip } from './replayPoses';
import { placeOf, skeleton } from './replaySkeleton.testing';

/** A ragdoll of the specs' skeleton: a ball about each part's middle, joints that let it bend. */
const part = (bone: string, mass: number, center: [number, number, number]): RagdollBody =>
  ({ bone, mass, center, inertia: [mass / 20, mass / 20, mass / 20], drag: [0.05, 0.5], balls: [[center[0], center[1], center[2], 0.1], [center[0] / 2, center[1] / 2, center[2] / 2, 0.1]] });
const down = (bone: string, to: string, cone = 50) => ({ bone, to, at: [0, 0, 0] as const, along: [[0, 0, -1], [0, 0, -1]] as const, side: [[0, 1, 0], [0, 1, 0]] as const, twist: 20, cone, plane: [-40, 40] as const });
const ragdoll: Ragdoll = {
  bodies: [part('b_pelvis', 30, [0, 0, 0.05]), part('b_spine2', 60, [0, 0, 0.2]), part('b_neck0', 25, [0, 0, 0.15]),
    ...['l', 'r'].flatMap(side => [part(`b_${side}_thigh`, 30, [0, 0, -0.25]), part(`b_${side}_calf`, 22, [0, 0, -0.27])])],
  joints: [down('b_spine2', 'b_pelvis', 20), down('b_neck0', 'b_spine2', 30), down('b_l_thigh', 'b_pelvis'), down('b_r_thigh', 'b_pelvis')],
  hinges: ['l', 'r'].map(side => ({ bone: `b_${side}_calf`, to: `b_${side}_thigh`, at: [0, 0, 0] as const, along: [[0, 0, -1], [0, 0, -1]] as const, side: [[1, 0, 0], [1, 0, 0]] as const, bend: [-90, 10] as const })),
  pairs: [],
};
const bones = poseBones(skeleton());
/** A recorded death that takes the root so far ahead (meters, along the file's x) in a second, sinking. */
const recorded = (ahead: number, left: number, limp = 1, drops = 0.2): RecordedDeath => ({
  ragdoll: limp, drops,
  clip: poseClip(bones, new THREE.AnimationClip('death', -1, [new THREE.VectorKeyframeTrack('b_pedestal.position', [0, 0.5, 1], [0, 0, 0, ahead / 2, -0.02, -left / 2, ahead, -0.05, -left].map(v => v / 3.048))])),
});
const library: DeathLibrary = { bones, ragdoll, recorded: new Map([['death:soft:back:gut', recorded(1.5, 0)], ['death:soft:front:head', recorded(-1.2, 0, 0.7)], ['death:soft:right:gut', recorded(0, 1.6)], ['death:hard:front:gut', recorded(-9, 0)]]) };

describe('deathFor', () => {
  const root = bones.names.indexOf('b_pedestal');
  const of = (speed: number, direction: number) => [...library.recorded].find(([, death]) => death === deathFor(library.recorded, root, speed, direction))![0];

  it('plays the soft death that goes the way they went, and the one ahead for who hardly moved', () => {
    expect(of(8, 0)).toBe('death:soft:back:gut');
    expect(of(8, 180)).toBe('death:soft:front:head');
    expect(of(8, 80)).toBe('death:soft:right:gut');
    expect(of(1, 180)).toBe('death:soft:back:gut');
  });

  it('has none without a recording', () => {
    expect(deathFor(new Map(), root, 8, 0)).toBeNull();
  });
});

describe('struck', () => {
  const middles = [0.1, 1.2, 0, 0.1, 0.6, 0, 0.1, 0.1, 0];
  const strength = (given: Float64Array, i: number) => Math.hypot(given[i * 3], given[i * 3 + 1], given[i * 3 + 2]);

  it('gives a blast\'s nearest part all of it and the furthest none, away and up', () => {
    const given = struck(middles, [-0.2, 1.2, 0], [1, 0], { push: 15, up: 1, reach: 9 });
    expect(strength(given, 0)).toBeCloseTo(15, 6);
    expect(strength(given, 1)).toBeGreaterThan(1);
    expect(strength(given, 2)).toBeCloseTo(0, 6);
    expect(given[0]).toBeGreaterThan(0);
    expect(given[1]).toBeGreaterThan(0);
    // Out of its reach, nothing
    expect(strength(struck(middles, [-0.2, 1.2, 0], [1, 0], { push: 15, up: 1, reach: 0.2 }), 0)).toBe(0);
  });

  it('gives a stroke to the part it hits, and little to the others', () => {
    const given = struck(middles, [-0.2, 1.2, 0], [0, 1], { push: 5, up: 0.25, reach: null });
    expect(strength(given, 0)).toBeCloseTo(5, 6);
    expect(given[2]).toBeGreaterThan(4);
    expect(strength(given, 1)).toBeLessThan(1);
  });
});

describe('dyingBody', () => {
  const setUp = (over: Partial<DyingStart> = {}, armed = false, from = library) => {
    const [group, model] = [new THREE.Group(), skeleton()];
    group.add(model);
    const weapon = new THREE.Mesh(new THREE.BoxGeometry(0.3, 0.05, 0.05));
    if (armed) model.getObjectByName('b_r_grip')!.add(weapon);
    const stand = (x: number) => () => { group.position.set(x, 0, 0); };
    const body = dyingBody(THREE, from, model, group, {
      blow: null, between: 0.05, before: stand(0), died: stand(0), speed: [0, 0, 0], aloft: 0, floor: 0, walls: [-30, -30, 30, 30], weapon: armed ? weapon : null, calm: false, ...over,
    });
    const at = (seconds: number, bone = 'b_pelvis') => {
      body!.pose(seconds, new THREE.Vector3());
      group.updateMatrixWorld(true);
      return placeOf(model, bone);
    };
    return { body, group, model, weapon, at };
  };

  it('plays a recorded death, carried on by the speed they had, and goes limp from it at its frame', () => {
    const { at, group } = setUp({ speed: [8, 0, 0] });
    const stood = at(0).y;

    // 8 m/s slowing by 17 m/s a second, and what the recording itself goes: standing still by half a second
    const [slid, later] = [group.position.clone(), at(0.5)];
    expect(slid.x).toBe(0);
    expect(later.x).toBeCloseTo((8 * 8) / 2 / 17 + 0.75, 1);
    expect(later.y).toBeGreaterThan(stood - 0.1);
    expect(at(0.99).y).toBeGreaterThan(stood - 0.15);
    expect(at(3.5).y).toBeLessThan(0.5);
    expect(at(0.5).distanceTo(later)).toBeLessThan(1e-6);
  });

  it('goes limp at once from a blow, thrown the way it went', () => {
    const { at } = setUp({ blow: { weapon: 'hammer', way: [0, 1] } });
    expect(at(0.2).z).toBeGreaterThan(0.3);
    expect(at(0.2).y).toBeGreaterThan(1.2);
    expect(at(4, 'b_neck0').y).toBeLessThan(0.6);

    const struckBy = (speed: number) => setUp({ blow: { weapon: 'other', way: [0, 1] }, speed: [speed, 0, 0] }).at(0.3).z;
    expect(struckBy(0)).toBeGreaterThan(struckBy(5));
  });

  it('goes limp a moment after leaving the floor', () => {
    const { at } = setUp({ died: () => undefined, speed: [3, 5, 0], aloft: 0.1 });
    // 0.1 s more of the recorded death, which goes ahead by itself; from then on only as fast as they flew
    expect(at(0.6).x).toBeCloseTo(3 * 0.6 + 0.15 + 1.5 * 0.5, 0);
    expect(at(0.6).x).toBeLessThan(3 * 0.6 + 1.3);
    expect(at(0.3).y).toBeGreaterThan(1.5);
    expect(at(4).y).toBeLessThan(0.5);
  });

  it('lets what they held go at the recording\'s frame, and puts it back in the hand before', () => {
    const { at, body, weapon, model } = setUp({ speed: [6, 0, 0] }, true);
    const inHand = weapon.position.clone();
    at(0.1);
    expect(weapon.position.distanceTo(inHand)).toBe(0);
    at(3);
    expect(weapon.getWorldPosition(new THREE.Vector3()).y).toBeLessThan(0.2);
    expect(weapon.getWorldPosition(new THREE.Vector3()).distanceTo(placeOf(model, 'b_r_hand'))).toBeGreaterThan(0.1);
    expect(weapon.getWorldScale(new THREE.Vector3()).x).toBeCloseTo(3.048, 3);
    body!.pose(0.1, new THREE.Vector3());
    expect(weapon.position.distanceTo(inHand)).toBeLessThan(1e-9);
  });

  it('lets what comes off the body fall a while after the death', () => {
    const [group, model] = [new THREE.Group(), skeleton()];
    group.add(model);
    const thruster = new THREE.Mesh(new THREE.BoxGeometry(0.1, 0.05, 0.05));
    model.getObjectByName('b_pelvis')!.add(thruster);
    const stand = () => { group.position.set(0, 0, 0); };
    const body = dyingBody(THREE, library, model, group, { blow: null, between: 0.05, before: stand, died: stand, speed: [6, 0, 0], aloft: 0, floor: 0, walls: [-30, -30, 30, 30], weapon: null, loose: [thruster], calm: false })!;
    const at = (seconds: number) => {
      body.pose(seconds, new THREE.Vector3());
      group.updateMatrixWorld(true);
      return thruster.getWorldPosition(new THREE.Vector3());
    };
    const hung = at(0);
    expect(hung.distanceTo(placeOf(model, 'b_pelvis'))).toBeLessThan(0.05);
    expect(at(comesOffAfter - 0.05).distanceTo(placeOf(model, 'b_pelvis'))).toBeLessThan(0.05);
    // Then it lies on the floor by itself, whatever the body does
    const lies = at(3.5);
    expect(lies.y).toBeLessThan(0.15);
    expect(at(3.9).distanceTo(lies)).toBeLessThan(0.02);
    expect(at(0).distanceTo(hung)).toBeLessThan(1e-6);
  });

  it('throws nobody for whoever asked for less motion', () => {
    const { at } = setUp({ blow: { weapon: 'hammer', way: [1, 0] }, speed: [15, 5, 0], calm: true });
    const down = at(4);
    expect(Math.hypot(down.x, down.z)).toBeLessThan(2);
    expect(down.y).toBeLessThan(0.5);
  });

  it('is limp at once without a recorded death, and nothing for a model without the ragdoll\'s bones', () => {
    const { at } = setUp({}, false, { ...library, recorded: new Map() });
    expect(at(1).y).toBeLessThan(1);
    expect(setUp({}, false, { ...library, ragdoll: { ...ragdoll, bodies: [...ragdoll.bodies, part('b_tail', 1, [0, 0, 0])] } }).body).toBeNull();
  });
});
