import * as THREE from 'three';
import { addAim, addLag, aimGrid, lagCurve, lagLeft, lagOf, mixPose, modelBones, poseBones, poseClip, PoseClip, poseOf, putPose, readPose, sampleClip } from './replayPoses';
import { skeleton } from './replaySkeleton.testing';

const about = (degrees: number, axis: [number, number, number] = [0, 0, 1]) => new THREE.Quaternion().setFromAxisAngle(new THREE.Vector3(...axis), (degrees * Math.PI) / 180).toArray();
const root = skeleton();
const bones = poseBones(root);
const [pelvis, spine] = ['b_pelvis', 'b_spine1'].map(name => bones.names.indexOf(name));
const turning = (name: string, ...degrees: number[]) => new THREE.QuaternionKeyframeTrack(`${name}.quaternion`, degrees.map((_, i) => i / 30), degrees.flatMap(d => about(d)));
const degreesOf = (turns: Float32Array, bone: number) => {
  const rest = new THREE.Quaternion().fromArray(bones.rest.turns, bone * 4);
  const now = new THREE.Quaternion().fromArray(turns, bone * 4);
  return (rest.invert().multiply(now).angleTo(new THREE.Quaternion()) * 180) / Math.PI;
};
const sampled = (clip: PoseClip, seconds: number) => {
  const pose = poseOf(bones.names.length);
  sampleClip(clip, seconds, pose);
  return pose;
};

describe('poseClip and sampleClip', () => {
  const clip = poseClip(bones, new THREE.AnimationClip('run', -1, [
    turning('b_pelvis', 0, 30, 90), turning('b_spine1', 20), turning('elsewhere', 5, 5),
    new THREE.VectorKeyframeTrack('b_pelvis.position', [0, 1 / 30, 2 / 30], [0, 0, 0.4, 0, 0, 0.6, 1, 0, 0.6]),
    new THREE.VectorKeyframeTrack('b_pelvis.scale', [0, 1 / 30], [1, 1, 1, 1, 1, 1]),
  ]));

  it('reads a clip between its keys, and leaves the bones it says nothing of at rest', () => {
    const { turns, places } = sampled(clip, 0.5 / 30);

    expect(degreesOf(turns, pelvis)).toBeCloseTo(15, 1);
    expect(degreesOf(turns, spine)).toBeCloseTo(20, 3);
    expect([...places.subarray(pelvis * 3, pelvis * 3 + 3)].map(v => Math.round(v * 100))).toEqual([0, 0, 50]);
    const head = bones.names.indexOf('b_head');
    expect([...turns.subarray(head * 4, head * 4 + 4)]).toEqual([...bones.rest.turns.subarray(head * 4, head * 4 + 4)]);
    expect(clip.posed.reduce((sum, posed) => sum + posed, 0)).toBe(2);
    // Before its first key and past its last, held there
    expect(degreesOf(sampled(clip, 9).turns, pelvis)).toBeCloseTo(90, 1);
    expect(degreesOf(sampled(clip, -1).turns, pelvis)).toBeCloseTo(0, 1);
  });

  it('mixes two poses by a share, or only some bones of them', () => {
    const [one, other] = [sampled(clip, 0), sampled(clip, 2 / 30)];
    mixPose(one, other, 0.5, clip.posed.map((_, bone) => Number(bone === pelvis)));

    expect(degreesOf(one.turns, pelvis)).toBeCloseTo(45, 3);
    expect(one.places[pelvis * 3]).toBeCloseTo(0.5, 6);
    mixPose(one, bones.rest, 1);
    expect(degreesOf(one.turns, spine)).toBeCloseTo(0, 1);
  });

  it('puts a pose on a model and reads it back', () => {
    const model = skeleton();
    const own = modelBones({ ...bones, names: [...bones.names, 'b_absent'] }, model);
    expect(own.at(-1)).toBeNull();
    const pose = sampled(clip, 1 / 30);
    putPose(pose, own);
    const back = poseOf(own.length);
    readPose(own, back);

    expect([...back.turns.subarray(0, pose.turns.length)].map(v => v.toFixed(5))).toEqual([...pose.turns].map(v => v.toFixed(5)));
    expect(model.getObjectByName('b_pelvis')!.position.z).toBeCloseTo(0.6, 6);
  });
});

describe('the lag of a change', () => {
  it('leaves nothing after its time, and dies away from all of it without a jump', () => {
    const { end, bend } = lagCurve(1, 0, 0.2);
    const left = [0, 0.05, 0.1, 0.15, 0.2, 0.3].map(t => lagLeft(1, 0, end, bend, t));

    expect(left[0]).toBe(1);
    expect(left[2]).toBeCloseTo(0.5, 6);
    expect(left.slice(-2).every(v => v > -1e-9 && v < 1e-9)).toBeTrue();
    for (let i = 1; i < left.length; i++) expect(left[i]).toBeLessThanOrEqual(left[i - 1]);
  });

  it('goes on closing as fast as it was, and is over sooner for it', () => {
    const { end, bend } = lagCurve(1, -50, 0.2);
    expect(end).toBeCloseTo(0.1, 9);
    expect((1 - lagLeft(1, -50, end, bend, 0.001)) / 0.001).toBeCloseTo(50, -1);
    expect(lagLeft(1, -50, end, bend, 0.099)).toBeGreaterThanOrEqual(-1e-6);
    // One that was opening does not go on opening
    expect(lagCurve(1, 50, 0.2).end).toBeCloseTo(0.2, 9);
  });

  it('takes a pose over from another at once, showing the one before until it has died away', () => {
    const [was, now] = [40, 10].map(degrees => sampled(poseClip(bones, new THREE.AnimationClip('pose', -1, [turning('b_spine1', degrees), new THREE.VectorKeyframeTrack('b_pelvis.position', [0], [0, 0, degrees / 100])])), 0));
    const lag = lagOf(was, was, 1 / 60, now, 0.2);
    const shown = (since: number) => {
      const pose = { turns: now.turns.slice(), places: now.places.slice() };
      addLag(pose, lag, since);
      return [degreesOf(pose.turns, spine), pose.places[pelvis * 3 + 2]];
    };

    expect(shown(0)[0]).toBeCloseTo(40, 1);
    expect(shown(0)[1]).toBeCloseTo(0.4, 5);
    expect(shown(0.1)[0]).toBeCloseTo(25, 1);
    expect(shown(0.2)[0]).toBeCloseTo(10, 1);
    expect(shown(1)[1]).toBeCloseTo(0.1, 5);
  });
});

describe('addAim', () => {
  const ways: [number, number][] = [[-50, -40], [-50, 40], [50, -40], [50, 40]];
  // Each way turns the spine by a number of its own
  const clip = poseClip(bones, new THREE.AnimationClip('aim', -1, [turning('b_spine1', 10, 20, 30, 40)]), true);
  const aimed = (left: number, up: number, share = 1) => {
    const pose = { turns: bones.rest.turns.slice(), places: bones.rest.places.slice() };
    addAim(pose, aimGrid(clip, ways, 30), left, up, share);
    return [degreesOf(pose.turns, spine), pose.places[spine * 3 + 2]];
  };

  it('puts the pose for an aim on top of what is there, between the ways it was made for', () => {
    expect(aimed(-50, -40)[0]).toBeCloseTo(10, 1);
    expect(aimed(50, 40)[0]).toBeCloseTo(40, 1);
    expect(aimed(0, 0)[0]).toBeCloseTo(25, 0);
    expect(aimed(-50, 0)[0]).toBeCloseTo(15, 0);
    // Further than any was made for, the furthest
    expect(aimed(180, 90)[0]).toBeCloseTo(40, 1);
    expect(aimed(50, 40, 0.5)[0]).toBeCloseTo(20, 0);
    expect(aimed(50, 40)[1]).toBeCloseTo(bones.rest.places[spine * 3 + 2], 6);
  });

  it('takes a file with one way across as that way everywhere', () => {
    const pose = { turns: bones.rest.turns.slice(), places: bones.rest.places.slice() };
    addAim(pose, aimGrid(clip, [[0, -90], [0, 0], [0, 45], [0, 90]], 30), 70, 0, 1);
    expect(degreesOf(pose.turns, spine)).toBeCloseTo(20, 1);
  });
});
