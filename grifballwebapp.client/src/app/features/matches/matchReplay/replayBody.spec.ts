import * as THREE from 'three';
import { asPosed, BodyBones, bodyBones, BodyChange, bodyMover } from './replayBody';
import { placeOf, skeleton } from './replaySkeleton.testing';

describe('bodyMover', () => {
  const nothing: BodyChange = { turn: 0, pitch: 0, dip: 0, floor: 0, left: null, right: null };
  let model: THREE.Group;
  let bones: BodyBones;
  const move = bodyMover(THREE);
  const change = (by: Partial<BodyChange>) => {
    asPosed(bones);
    move(bones, { ...nothing, ...by });
  };
  /** The way from one bone to another, as the scene has it. */
  const way = (from: string, to: string) => placeOf(model, to).sub(placeOf(model, from)).normalize();
  beforeEach(() => {
    model = skeleton();
    bones = bodyBones(model)!;
  });

  it('leaves a body that has nothing to do as its clips posed it', () => {
    const before = ['b_head', 'b_l_toe', 'b_r_hand'].map(name => placeOf(model, name));
    change({});
    ['b_head', 'b_l_toe', 'b_r_hand'].forEach((name, i) => expect(placeOf(model, name).distanceTo(before[i])).withContext(name).toBeLessThan(0.002));
  });

  it('turns the hips and legs and keeps the chest to the aim', () => {
    change({ turn: Math.PI / 4 });

    // Left is -z in the scene: the right hip comes round ahead
    const hips = way('b_r_thigh', 'b_l_thigh');
    expect(Math.atan2(-hips.x, -hips.z)).toBeCloseTo(Math.PI / 4, 4);
    const toes = way('b_l_foot', 'b_l_toe').setY(0).normalize();
    expect(Math.atan2(-toes.z, toes.x)).toBeCloseTo(Math.PI / 4, 4);
    // The chest all but a fifth, as in the game's own aiming; the head wholly
    const shoulders = way('b_r_upperarm', 'b_l_upperarm');
    expect(Math.atan2(-shoulders.x, -shoulders.z)).toBeCloseTo(0.2 * Math.PI / 4, 4);
    const front = new THREE.Vector3(1, 0, 0).transformDirection(model.getObjectByName('b_head')!.matrixWorld);
    expect(front.y).toBeCloseTo(0, 6);
    expect(front.x).toBeCloseTo(1, 6);
  });

  it('raises the head with the aim, and the chest less', () => {
    change({ pitch: 0.6 });
    // Looking up leans the chest back a little
    const chest = way('b_spine3', 'b_neck0');
    expect(Math.atan2(-chest.x, chest.y)).toBeCloseTo(0.6 * 0.3, 3);
    const looks = () => Math.asin(new THREE.Vector3(0, 0, 1).transformDirection(model.getObjectByName('b_head')!.matrixWorld).x);
    model.updateMatrixWorld(true);
    expect(-looks()).toBeCloseTo(0.6 * 0.7, 3);
    change({ pitch: -0.6 });
    expect(way('b_spine3', 'b_neck0').x).toBeCloseTo(Math.sin(0.18), 3);
  });

  it('gives at the knees, the feet staying where they stand', () => {
    const [foot, hips] = [placeOf(model, 'b_l_foot'), placeOf(model, 'b_pelvis')];
    change({ dip: 0.15 });

    expect(hips.y - placeOf(model, 'b_pelvis').y).toBeCloseTo(0.15, 4);
    expect(placeOf(model, 'b_l_foot').distanceTo(foot)).toBeLessThan(0.003);
    // The knee goes ahead, not back
    expect(placeOf(model, 'b_l_calf').x).toBeGreaterThan(0.2);
  });

  it('puts a foot on its spot, and one that swings not', () => {
    const ball = placeOf(model, 'b_l_toe');
    const spot = { ahead: ball.x + 0.12, left: -ball.z + 0.05, hold: 1, lift: 0 };
    change({ left: spot, right: { ...spot, hold: 0 } });

    expect(placeOf(model, 'b_l_toe').x).toBeCloseTo(ball.x + 0.12, 3);
    expect(placeOf(model, 'b_l_toe').z).toBeCloseTo(ball.z - 0.05, 3);
    expect(placeOf(model, 'b_r_toe').x).toBeCloseTo(ball.x, 3);
    // Too far for a step: it is let go rather than torn there
    change({ left: { ...spot, ahead: ball.x + 0.9 } });
    expect(placeOf(model, 'b_l_toe').x).toBeCloseTo(ball.x, 3);
  });

  it('carries a swinging foot higher, and keeps feet out of the floor', () => {
    const height = placeOf(model, 'b_l_foot').y;
    change({ left: { ahead: 0, left: 0, hold: 0, lift: 0.08 } });
    expect(placeOf(model, 'b_l_foot').y).toBeCloseTo(height + 0.08, 3);
    // The floor 10 cm higher than the clip takes it to be: both feet stand on it
    change({ floor: 0.1 });
    for (const foot of ['b_l_foot', 'b_r_foot']) expect(placeOf(model, foot).y).toBeGreaterThan(0.1 + 0.145);
    // In the air there is none near
    change({ floor: -2 });
    expect(placeOf(model, 'b_l_foot').y).toBeCloseTo(height, 3);
  });

  it('gives the body back as the clips posed it, so that nothing is turned twice', () => {
    const before = bones.posed.map(({ bone }) => bone.quaternion.clone());
    move(bones, { ...nothing, turn: 1, pitch: 0.5, dip: 0.1 });
    asPosed(bones);
    asPosed(bones);

    bones.posed.forEach(({ bone }, i) => expect(bone.quaternion.angleTo(before[i])).withContext(bone.name).toBeLessThan(1e-6));
    expect(bones.pelvis.position.z).toBeCloseTo(0.4, 9);
  });

  it('is not for a model without the game\'s bones', () => {
    expect(bodyBones(new THREE.Group())).toBeNull();
    model.getObjectByName('b_r_calf')!.name = 'other';
    expect(bodyBones(model)).toBeNull();
  });
});
