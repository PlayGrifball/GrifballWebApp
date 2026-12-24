import * as THREE from 'three';
import { droppedOf, fallingBody, goingBy, heldPose, holdPose, jointsOf, measureWeapon } from './replayFall';
import { fallJoints } from './replayRagdoll';
import { placeOf, skeleton } from './replaySkeleton.testing';

/** A skeleton in a group somewhere on the court, with a hammer (a bar a meter long) in its hand. */
function armed() {
  const model = skeleton();
  const group = new THREE.Group().add(model);
  group.position.set(4, 0, -2);
  group.rotation.y = 0.7;
  const hammer = new THREE.Group();
  hammer.add(new THREE.Mesh(new THREE.BoxGeometry(1 / 3.048, 0.05, 0.02)));
  model.getObjectByName('b_r_grip')!.add(hammer);
  group.updateMatrixWorld(true);
  return { model, group, hammer };
}
const walls = [-30, -30, 30, 30] as const;

describe('fallingBody', () => {
  const falling = (speed: [number, number, number]) => {
    const { model, group, hammer } = armed();
    const at = jointsOf(THREE, model)!;
    const going = Float64Array.from(at, (_, i) => speed[i % 3]);
    return { model, group, hammer, at, body: fallingBody(THREE, model, { at, going, floor: 0, walls }, hammer) };
  };

  it('begins in the very pose they died in', () => {
    const { model, hammer, at, body } = falling([5, 2, 0]);
    const before = [...fallJoints, 'b_l_middle3', 'b_spine2'].map(name => placeOf(model, name));
    const weapon = hammer.getWorldPosition(new THREE.Vector3());
    const hips = body.pose(0);
    model.updateMatrixWorld(true);

    expect(hips.distanceTo(new THREE.Vector3(at[0], at[1], at[2]))).toBeLessThan(1e-5);
    [...fallJoints, 'b_l_middle3', 'b_spine2'].forEach((name, i) => expect(placeOf(model, name).distanceTo(before[i])).withContext(name).toBeLessThan(1e-4));
    expect(hammer.getWorldPosition(new THREE.Vector3()).distanceTo(weapon)).toBeLessThan(1e-4);
  });

  it('has the bones follow the falling joints, wherever the group is put', () => {
    const { model, group, body } = falling([7, 3, 2]);
    for (const seconds of [0.2, 0.7, 1.4, 3]) {
      const points = Float32Array.from(body.fall.at(seconds));
      group.position.set(points[0], 0, points[2]);
      body.pose(seconds);
      group.updateMatrixWorld(true);
      // The limbs' ends: every bone above them is turned right when they are where the fall has them
      for (const name of ['b_pelvis', 'b_l_forearm', 'b_r_hand', 'b_l_calf', 'b_r_foot', 'b_head'] as const) {
        const i = fallJoints.indexOf(name) * 3;
        expect(placeOf(model, name).distanceTo(new THREE.Vector3(points[i], points[i + 1], points[i + 2]))).withContext(`${name} at ${seconds} s`).toBeLessThan(0.16);
      }
    }
  });

  it('lays the fingers and the weapon on the floor, neither in it', () => {
    const { model, group, hammer, body } = falling([4, 1, -3]);
    body.pose(4);
    group.updateMatrixWorld(true);

    for (const finger of ['b_l_middle3', 'b_r_middle3']) expect(placeOf(model, finger).y).withContext(finger).toBeGreaterThan(0.02);
    const box = new THREE.Box3().setFromObject(hammer);
    expect(box.min.y).toBeGreaterThan(-0.06);
    expect(box.max.y).toBeLessThan(0.6);
    // Still a hammer: its length is what it was
    const size = new THREE.Vector3(1 / 3.048, 0, 0).applyMatrix4(hammer.matrixWorld).distanceTo(hammer.getWorldPosition(new THREE.Vector3()));
    expect(size).toBeCloseTo(1, 3);
  });

  it('falls with empty hands too', () => {
    const { model } = armed();
    const at = jointsOf(THREE, model)!;
    const body = fallingBody(THREE, model, { at, going: new Float64Array(at.length), floor: 0, walls }, null);
    expect(body.pose(2).y).toBeLessThan(0.5);
    expect(body.fall.at(2)).toHaveSize(fallJoints.length * 3);
  });
});

describe('jointsOf and droppedOf', () => {
  it('are nothing for a model without the bones, or a weapon with nothing drawn', () => {
    expect(jointsOf(THREE, new THREE.Group())).toBeNull();
    expect(droppedOf(THREE, new THREE.Group())).toBeNull();
  });

  it('measure a weapon as its model comes, hidden at no size, for a fall when its meshes are gone', () => {
    const { hammer } = armed();
    hammer.scale.setScalar(0);
    measureWeapon(THREE, hammer);
    hammer.clear();
    hammer.scale.setScalar(1);
    const { points } = droppedOf(THREE, hammer)!;
    expect(Math.hypot(points[0] - points[3], points[1] - points[4], points[2] - points[5])).toBeCloseTo(0.92, 2);
  });

  it('take a weapon\'s ends along its length', () => {
    const { points } = droppedOf(THREE, armed().hammer)!;
    expect(Math.hypot(points[0] - points[3], points[1] - points[4], points[2] - points[5])).toBeCloseTo(0.92, 2);
  });
});

describe('goingBy', () => {
  it('adds the blow to each joint\'s own speed, turning them about their middle', () => {
    const going = goingBy([1, 1, 0, 1, 3, 0], [0.9, 1, 0, 0.9, 3, 0], 0.05, { push: [0, 2, 0], spin: [0, 0, 1] });

    // 2 m/s ahead; the upper joint is turned backward, the lower ahead
    [3, 2, 0, 1, 2, 0].forEach((speed, i) => expect(going[i]).toBeCloseTo(speed, 9));
    // A jump of the film's is no speed
    expect(goingBy([5, 0, 0], [0, 0, 0], 0.05, { push: [0, 0, 0], spin: [0, 0, 0] })[0]).toBe(22);
    // Nor does a blow on top of that fling a body out of sight, along the floor or up
    const [far, high] = goingBy([1, 0, 0], [0, 0, 0], 0.05, { push: [10, 30, 0], spin: [0, 0, 0] });
    expect([far, high]).toEqual([22, 8]);
  });
});

describe('heldPose', () => {
  it('puts a model back as it was held, and which weapon was seen', () => {
    const { model, hammer } = armed();
    const held = heldPose(model, [hammer]);
    const hand = model.getObjectByName('b_r_hand')!;
    hand.position.set(9, 9, 9);
    hammer.visible = false;
    hand.visible = false;
    holdPose(held);

    expect(hand.position.x).toBeCloseTo(0.02, 9);
    expect(hammer.visible).toBeTrue();
    // Only the weapons are shown and hidden with it
    expect(hand.visible).toBeFalse();
  });
});
