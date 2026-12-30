import * as THREE from 'three';
import { Drag, handPoses, PosedBones, posedBones, poseEases, PoseHandle, poseHandles, poseShare } from './replayPosing';
import { placeOf, skeleton } from './replaySkeleton.testing';

describe('replayPosing', () => {
  let model: THREE.Group, bones: PosedBones, poses: ReturnType<typeof handPoses>;
  const pull = (x: number, y: number, z = 0): Drag => ({ by: new THREE.Vector3(x, y, z), across: 0, down: 0, side: new THREE.Vector3(1, 0, 0), turns: false });
  const place = (handle: PoseHandle) => poses.place(bones, handle, new THREE.Vector3());
  const length = (a: string, b: string) => placeOf(model, a).distanceTo(placeOf(model, b));
  beforeEach(() => {
    model = skeleton();
    bones = posedBones(model)!;
    poses = handPoses(THREE, 60);
  });

  it('has a handle for every part, and none for a model without the bones', () => {
    for (const { handle } of poseHandles) expect(place(handle).y).withContext(handle).toBeGreaterThan(0);
    expect(place('head').y).toBeCloseTo(placeOf(model, 'b_head').y + 0.12, 6);
    expect(posedBones(new THREE.Group())).toBeNull();
  });

  it('brings a hand and a foot where they are dragged, the bones as long as they were', () => {
    for (const [handle, limb] of [['leftHand', ['b_l_upperarm', 'b_l_forearm', 'b_l_hand']], ['rightFoot', ['b_r_thigh', 'b_r_calf', 'b_r_foot']]] as const) {
      const to = place(handle).add(new THREE.Vector3(0.15, 0.2, 0.05)), [upper, lower] = [length(limb[0], limb[1]), length(limb[1], limb[2])], root = placeOf(model, limb[0]);
      poses.drag(0, bones, 100, handle, pull(0.15, 0.2, 0.05));

      expect(place(handle).distanceTo(to)).withContext(handle).toBeLessThan(1e-4);
      expect(length(limb[0], limb[1])).toBeCloseTo(upper, 5);
      expect(length(limb[1], limb[2])).toBeCloseTo(lower, 5);
      expect(placeOf(model, limb[0]).distanceTo(root)).toBeLessThan(1e-6);
    }
  });

  it('stretches an arm toward what it cannot reach, and no further', () => {
    const shoulder = placeOf(model, 'b_l_upperarm');
    poses.drag(0, bones, 100, 'leftHand', pull(10, 0));
    expect(place('leftHand').distanceTo(shoulder)).toBeCloseTo((length('b_l_upperarm', 'b_l_forearm') + length('b_l_forearm', 'b_l_hand')) * 0.999, 4);
  });

  it('keeps a foot turned as it stood, and turns a hand by itself when asked', () => {
    const turned = (name: string) => model.getObjectByName(name)!.getWorldQuaternion(new THREE.Quaternion());
    const foot = turned('b_l_foot'), hand = turned('b_l_hand'), at = place('leftHand');
    poses.drag(0, bones, 100, 'leftFoot', pull(0.2, 0.2));
    expect(turned('b_l_foot').angleTo(foot)).toBeLessThan(1e-4);
    poses.drag(0, bones, 100, 'leftHand', { ...pull(1, 1), across: 50, turns: true });
    expect(turned('b_l_hand').angleTo(hand)).toBeCloseTo(0.5, 4);
    expect(place('leftHand').distanceTo(at)).toBeLessThan(1e-6);
  });

  it('swings an elbow about the arm, the hand staying where it is', () => {
    const [hand, elbow] = [place('leftHand'), place('leftElbow')];
    poses.drag(0, bones, 100, 'leftElbow', pull(0, 0, -0.3));
    expect(place('leftHand').distanceTo(hand)).toBeLessThan(1e-4);
    expect(place('leftElbow').z).toBeLessThan(elbow.z - 0.005);
    // Straight along the arm there is no side to swing it to
    const now = place('leftElbow');
    poses.drag(0, bones, 100, 'leftElbow', pull(0, 0));
    expect(place('leftElbow').distanceTo(now)).toBeLessThan(1e-4);
  });

  it('lets the hips down with the feet where they stand, and turns the chest and the head', () => {
    const [foot, hips, hand] = [place('leftFoot'), place('hips'), place('rightHand')];
    poses.drag(0, bones, 100, 'hips', pull(0, -0.2));
    expect(place('hips').y).toBeCloseTo(hips.y - 0.2, 4);
    expect(place('leftFoot').distanceTo(foot)).toBeLessThan(1e-3);
    const front = () => new THREE.Vector3(1, 0, 0).transformDirection(model.getObjectByName('b_head')!.matrixWorld);
    const before = front();
    poses.drag(0, bones, 100, 'chest', { ...pull(0, 0), across: 60 });
    expect(front().angleTo(before)).toBeCloseTo(0.6, 4);
    expect(place('rightHand').distanceTo(hand)).toBeGreaterThan(0.05);
    poses.drag(0, bones, 100, 'head', { ...pull(0, 0), across: -60 });
    expect(front().angleTo(before)).toBeLessThan(1e-3);
  });

  it('is played into and out of about its moment, the film\'s own pose given back each time', () => {
    const film = place('leftHand');
    poses.drag(0, bones, 100, 'leftHand', pull(0.1, 0.3));
    const posed = place('leftHand');
    const at = (tick: number) => {
      poses.off(0);
      expect(place('leftHand').distanceTo(film)).toBeLessThan(1e-6);
      poses.on(0, bones, tick);
      return place('leftHand');
    };
    expect(at(100).distanceTo(posed)).toBeLessThan(1e-6);
    const half = at(115);
    expect(half.distanceTo(posed)).toBeGreaterThan(0.01);
    expect(half.distanceTo(film)).toBeGreaterThan(0.01);
    expect(at(100 + 60 * poseEases).distanceTo(film)).toBeLessThan(1e-6);
    expect([poseShare(0), poseShare(poseEases / 2), poseShare(-poseEases)]).toEqual([1, 0.5, 0]);
  });

  it('has a pose for each moment of each player, changed when dragged on, and lets go of one or all', () => {
    poses.drag(0, bones, 100, 'leftHand', pull(0, 0.1));
    poses.drag(0, bones, 101, 'leftHand', pull(0, 0.1));
    poses.drag(0, bones, 400, 'leftHand', pull(0, 0.1));
    poses.drag(1, bones, 100, 'leftHand', pull(0, 0.1));
    expect(poses.count()).toBe(3);
    expect([poses.has(0, 100), poses.has(0, 200), poses.has(2, 100)]).toEqual([true, false, false]);
    poses.clear(0, 100);
    poses.clear(2, 100);
    expect([poses.has(0, 100), poses.has(0, 400), poses.count()]).toEqual([false, true, 2]);
    poses.clear();
    expect(poses.count()).toBe(0);
    // Nothing kept, nothing to put back
    poses.forget(0);
    poses.off(0);
    poses.on(0, bones, 100);
    expect(poses.has(1, 100)).toBeFalse();
  });
});
