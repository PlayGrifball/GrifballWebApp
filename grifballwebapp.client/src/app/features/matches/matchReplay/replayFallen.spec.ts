import * as THREE from 'three';
import { asPosed, bodyBones } from './replayBody';
import { deathAt } from './replayDeath';
import { fallenBodies, Faller, lastAloft, lastSpeed } from './replayFallen';
import { readReplay, ReplayLife } from './replayFile';
import { sampleReplayFile } from './replayFile.testing';
import { poseBones } from './replayPoses';
import { placeOf, skeleton } from './replaySkeleton.testing';

const meters = 0.3048;

describe('fallenBodies', () => {
  const replay = readReplay(sampleReplayFile());
  const bo = replay.players.find(p => p.id === 1)!;
  const death = deathAt(replay, bo, 1201)!;
  const setUp = (calm = false, drawn = true) => {
    const model = skeleton();
    const group = new THREE.Group().add(model);
    const who: Faller = { group, model: drawn ? model : null, body: bodyBones(model), weapons: [] };
    let posed = 0;
    const bodies = fallenBodies(THREE, replay, meters, (_, moment) => {
      posed++;
      asPosed(who.body!);
      group.position.set(moment.x * meters, 0, -moment.y * meters);
      group.rotation.y = 0;
    }, calm);
    return { model, group, who, bodies, posed: () => posed };
  };

  it('throws the body from where they died, and has it lie there until it is given back', () => {
    const { model, group, who, bodies } = setUp();
    const stood = placeOf(model, 'b_head').y;

    expect(bodies.down(1)).toBeNull();
    expect(bodies.show(1, who, death, 1201)).toBeTrue();
    expect(bodies.down(1)).withContext('still up').toBeNull();
    expect(Math.abs(placeOf(model, 'b_head').y - stood)).toBeLessThan(0.15);
    expect(bodies.died(1)!.player).toBe(bo);
    bodies.show(1, who, death, 1440);
    group.updateMatrixWorld(true);
    // Away from Ana, who stood at the court's middle
    expect(group.position.x).toBeGreaterThan(5 * meters + 3);
    expect(group.position.z).toBeLessThan(-5 * meters - 3);
    expect(placeOf(model, 'b_head').y).toBeLessThan(0.5);
    const down = bodies.down(1)!, lies = placeOf(model, 'b_pelvis');
    expect(Math.hypot(down[0] - lies.x, down[2] - lies.z)).toBeLessThan(1e-6);

    bodies.rise(1);
    expect(bodies.died(1)).toBeNull();
    group.position.set(0, 0, 0);
    group.rotation.y = 0;
    group.updateMatrixWorld(true);
    expect(placeOf(model, 'b_head').distanceTo(placeOf(skeleton(), 'b_head'))).toBeLessThan(1e-6);
  });

  it('shows the same body at a moment whether played, jumped into or scrubbed back', () => {
    const [played, jumped] = [setUp(), setUp()];
    const hand = (of: typeof played, tick: number) => {
      of.bodies.show(1, of.who, death, tick);
      of.group.updateMatrixWorld(true);
      return placeOf(of.model, 'b_l_hand');
    };
    const seen = new Map<number, THREE.Vector3>();
    for (let tick = 1201; tick < 1400; tick++) seen.set(tick, hand(played, tick));

    expect(hand(jumped, 1300).distanceTo(seen.get(1300)!)).toBe(0);
    expect(hand(jumped, 1230).distanceTo(seen.get(1230)!)).toBe(0);
    jumped.bodies.rise(1);
    expect(hand(jumped, 1230).distanceTo(seen.get(1230)!)).toBe(0);
    // Worked out once: the two poses it began from
    expect(jumped.posed()).toBe(2);
  });

  it('lets the armor ability come off, gone a moment after the death, and has it back on whoever lives', () => {
    const { model, who, bodies } = setUp(), thruster = Object.assign(new THREE.Group(), { name: 'thruster' });
    model.getObjectByName('b_pelvis')!.add(thruster);
    const seen = (tick: number) => {
      bodies.show(1, who, death, tick);
      return thruster.visible;
    };

    expect([seen(1201), seen(1210), seen(1440), seen(1202)]).toEqual([true, false, false, true]);
    seen(1440);
    bodies.rise(1);
    expect(thruster.visible).toBeTrue();
    // A match without: there is none to hide
    thruster.removeFromParent();
    expect(bodies.show(1, who, death, 1440)).toBeTrue();
  });

  it('works a fall out again when the model or the clips have changed', () => {
    const { who, bodies, posed } = setUp();
    bodies.show(1, who, death, 1210);
    bodies.forget(0);
    bodies.show(1, who, death, 1211);
    expect(posed()).toBe(2);
    bodies.forget(1);
    expect(bodies.died(1)).toBeNull();
    bodies.show(1, who, death, 1212);
    expect(posed()).toBe(4);
    bodies.forget();
    bodies.show(1, who, death, 1213);
    expect(posed()).toBe(6);
  });

  it('throws nobody for whoever asked for less motion: they sink down where they stood', () => {
    const { model, group, who, bodies } = setUp(true);
    bodies.show(1, who, death, 1440);
    group.updateMatrixWorld(true);

    expect(Math.hypot(group.position.x - 5 * meters, group.position.z + 5 * meters)).toBeLessThan(1);
    expect(placeOf(model, 'b_pelvis').y).toBeLessThan(0.5);
  });

  it('lets the dead go the game\'s way when it has the game\'s ragdoll', () => {
    const { model, group, who } = setUp();
    const body = { bone: 'b_pelvis', mass: 30, center: [0, 0, 0], inertia: [1, 1, 1], drag: [0, 0], balls: [[0, 0, 0, 0.2]] } as const;
    const library = { bones: poseBones(skeleton()), recorded: new Map(), ragdoll: { bodies: [body], joints: [], hinges: [], pairs: [] } };
    const bodies = fallenBodies(THREE, replay, meters, (_, moment) => { group.position.set(moment.x * meters, 0, -moment.y * meters); }, false, () => library);

    expect(bodies.show(1, who, death, 1201)).toBeTrue();
    expect(bodies.show(1, who, death, 1440)).toBeTrue();
    group.updateMatrixWorld(true);
    // Its one part, a ball of 0.2 m, lies on the floor
    expect(placeOf(model, 'b_pelvis').y).toBeCloseTo(0.2, 1);
    bodies.rise(1);
    group.position.set(0, 0, 0);
    group.rotation.y = 0;
    group.updateMatrixWorld(true);
    expect(placeOf(model, 'b_head').distanceTo(placeOf(skeleton(), 'b_head'))).toBeLessThan(1e-5);
  });

  it('shows no body of a player whose model has not come, or is not a Spartan\'s', () => {
    const { who, bodies } = setUp(false, false);
    expect(bodies.show(1, who, death, 1210)).toBeFalse();
    const other = setUp();
    other.model.getObjectByName('b_head')!.name = 'other';
    expect(other.bodies.show(1, other.who, death, 1210)).toBeFalse();
    expect(other.bodies.show(1, other.who, death, 1211)).toBeFalse();
    expect(other.posed()).toBe(2);
  });
});

describe('how a life ended', () => {
  const life = (t: number[], x: number[], above: number[]) => ({ t: Float64Array.from(t), x: Float64Array.from(x), y: Float64Array.from(x), above: Float64Array.from(above) }) as unknown as ReplayLife;

  it('tells the speed by the last two places, unless they are too far apart to', () => {
    const [ahead, up, side] = lastSpeed(life([0, 3, 6], [0, 0, 2], [0, 0, 1]), 60, meters);
    expect(ahead).toBeCloseTo(2 * meters * 20, 6);
    expect(up).toBeCloseTo(meters * 20, 6);
    expect(side).toBeCloseTo(-2 * meters * 20, 6);
    expect(lastSpeed(life([0, 60], [0, 9], [0, 0]), 60, meters)).toEqual([0, 0, 0]);
    expect(lastSpeed(life([0], [0], [0]), 60, meters)).toEqual([0, 0, 0]);
  });

  it('tells how long they had been in the air', () => {
    expect(lastAloft(life([0, 3, 6, 12], [0, 0, 0, 0], [0, 1, 2, 2]), 60, meters)).toBeCloseTo(9 / 60, 9);
    expect(lastAloft(life([0, 3], [0, 0], [1, 0]), 60, meters)).toBe(0);
  });
});
