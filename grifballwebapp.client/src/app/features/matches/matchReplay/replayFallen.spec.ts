import * as THREE from 'three';
import { asPosed, bodyBones } from './replayBody';
import { deathAt } from './replayDeath';
import { fallenBodies, Faller } from './replayFallen';
import { readReplay } from './replayFile';
import { sampleReplayFile } from './replayFile.testing';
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

    expect(bodies.show(1, who, death, 1201)).toBeTrue();
    expect(Math.abs(placeOf(model, 'b_head').y - stood)).toBeLessThan(0.15);
    expect(bodies.died(1)!.player).toBe(bo);
    bodies.show(1, who, death, 1440);
    group.updateMatrixWorld(true);
    // Away from Ana, who stood at the court's middle
    expect(group.position.x).toBeGreaterThan(5 * meters + 3);
    expect(group.position.z).toBeLessThan(-5 * meters - 3);
    expect(placeOf(model, 'b_head').y).toBeLessThan(0.5);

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
