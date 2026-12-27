import { ClipFacts } from './replayAnimation';
import { momentsAt, readReplay, ReplayFile } from './replayFile';
import { sampleReplayFile } from './replayFile.testing';
import { shorter } from './replayMotion';
import { landingDip, playerMover, StrideSet } from './replayMover';

const meters = 0.3048;
const clip = (duration: number, speed = 0, replacement = false): ClipFacts => ({ duration, speed, replacement });
const set: StrideSet = {
  facts: new Map([
    ['combat:hammer:idle', clip(5)], ['combat:hammer:locomote_run_front', clip(0.8, 6)], ['combat:hammer:locomote_walk_front', clip(1, 3)], ['sprint:hammer:move_front_fast', clip(0.6, 9)],
    ['combat:hammer:melee_lunge', clip(3, 0, true)], ['combat:hammer:melee_lunge_unaimed', clip(3, 0, true)], ['combat:hammer:ready', clip(0.7, 0, true)],
  ]),
  falls: new Map(['combat:hammer:idle', 'combat:hammer:locomote_run_front', 'combat:hammer:locomote_walk_front', 'sprint:hammer:move_front_fast'].map(name =>
    [name, { middle: 0, left: [0, 0.1], right: [0, -0.1], stands: 0.3 }])),
};
/** Ana stands until tick 900 and then runs along +x at `speed` feet a second, facing `yaw` steps. */
const runs = (speed: number, over: Partial<ReplayFile> = {}, yaw = 0, pitch = 0) => {
  const steps = Array.from({ length: 401 }, (_, i) => i);
  const file = sampleReplayFile({ ball: { carries: [], loose: [] }, ...over });
  file.lives[0] = {
    player: 0, t: steps.map(i => i === 0 ? 600 : 3), x: steps.map(i => i > 100 ? speed : 0), y: steps.map(() => 0), z: steps.map(i => i === 0 ? 9500 : 0),
    yaw: steps.map(() => yaw), pitch: steps.map(() => pitch),
  };
  return readReplay(file);
};
const poseAt = (replay: ReturnType<typeof runs>, tick: number) => {
  const moment = momentsAt(replay, tick).find(m => m.player.id === 0)!;
  return playerMover(replay, meters).pose(moment, moment.yaw ?? 0, 'hammer', set);
};
const clips = (pose: ReturnType<typeof poseAt>) => pose.layers.map(layer => layer.clip.split(':').pop());

describe('playerMover', () => {
  it('holds a runner\'s foot on the spot it came down on', () => {
    const replay = runs(20);
    const spots = [];
    for (let tick = 1000; tick < 1060; tick++) {
      const { x, change } = poseAt(replay, tick);
      if (change.left!.hold > 0.99) spots.push(x * meters + change.left!.ahead);
    }

    // Two or three steps in a second, each of many moments on one spot
    expect(spots.length).toBeGreaterThan(12);
    const places = new Set(spots.map(spot => spot.toFixed(3)));
    expect(places.size).toBeLessThanOrEqual(3);
  });

  it('counts the steps a runner takes, and none of who stands or flies', () => {
    const stepsAt = (replay: ReturnType<typeof runs>, tick: number) => playerMover(replay, meters).steps(momentsAt(replay, tick).find(m => m.player.id === 0)!, 'hammer', set);
    const replay = runs(20);
    expect(stepsAt(replay, 700)).toBeNull();
    const [before, after] = [stepsAt(replay, 1000)!, stepsAt(replay, 1060)!];
    // 6 meters a second, 4.8 a stride of two
    expect(after - before).toBeGreaterThanOrEqual(2);
    expect(after - before).toBeLessThanOrEqual(3);
  });

  it('lets a standing player\'s feet be, and tells the floor under one in the air', () => {
    expect(poseAt(runs(20), 700).change).toEqual({ turn: 0, pitch: 0, dip: 0, floor: -0, left: null, right: null });
  });

  it('turns a sprinter\'s hips the way they go, and lowers the chest with the aim by less than one who stands', () => {
    // 30 ft/s along +x, aiming 0.4 radians to the left of it and 0.4 down
    const sprints = poseAt(runs(30, {}, 80, -80), 1100);
    expect(sprints.change.turn).toBeCloseTo(-0.4, 1);
    expect(sprints.change.pitch).toBeCloseTo(-0.4 * 0.4, 2);
    expect(poseAt(runs(30, {}, 80, -80), 700).change.pitch).toBeCloseTo(-0.4, 6);
  });

  it('swings on the run when a swing begun standing runs on', () => {
    const swinging = (melee: number) => clips(poseAt(runs(20, { actions: { jump: [], melee: [[melee, 0]], thrust: [], sprint: [] } }), melee + 15));
    expect(swinging(890).at(-1)).toBe('melee_lunge_unaimed');
    expect(swinging(700).at(-1)).toBe('melee_lunge');
  });

  it('throws the ball with the ball\'s own clip, whatever is in the hands next', () => {
    const throws = clip(1.1, 0, true);
    const replay = runs(20, { ball: { carries: [[0, 700, 800]], loose: [{ from: 801, at: [0, 0] }] } });
    const throwAt = (tick: number, facts: ClipFacts | undefined = throws) => {
      const moment = momentsAt(replay, tick).find(m => m.player.id === 0)!;
      return playerMover(replay, meters).pose(moment, 0, 'hammer', set, facts);
    };

    const { throwing, layers } = throwAt(806);
    expect(throwing).toBeTrue();
    expect(layers.at(-1)!.clip).toBe('combat:ball:throw_ball');
    // The ball leaves the hand 0.12 s in, and went a tenth of a second ago
    expect(layers.at(-1)!.time).toBeCloseTo(0.22, 6);
    expect(layers.at(-1)!.weight).toBe(1);
    expect(layers.map(layer => layer.clip)).not.toContain('combat:hammer:ready');
    for (const tick of [790, 832]) expect(throwAt(tick).throwing).withContext(`tick ${tick}`).toBeFalse();
    expect(playerMover(replay, meters).pose(momentsAt(replay, 806).find(m => m.player.id === 0)!, 0, 'hammer', set).throwing).toBeFalse();
  });

  it('cuts a swing short when something else is taken into the hands, and draws that', () => {
    const actions = { jump: [], melee: [[700, 0]], thrust: [], sprint: [] };
    const weapons = [{ tick: 600, player: 0, weapon: 'Energy Sword' }, { tick: 720, player: 0, weapon: 'Gravity Hammer' }];
    const replay = runs(20, { actions, weapons });

    expect(clips(poseAt(replay, 715))).toContain('melee_lunge');
    expect(clips(poseAt(replay, 735))).toEqual(['idle', 'ready']);
    expect(clips(poseAt(replay, 800))).toEqual(['idle']);
  });
});

describe('landingDip', () => {
  it('goes down fast, further from higher, and comes up again', () => {
    expect(landingDip(null)).toBe(0);
    expect(landingDip({ since: 0, peak: 2 })).toBe(0);
    expect(landingDip({ since: 0.07, peak: 2 })).toBeCloseTo(0.14, 6);
    expect(landingDip({ since: 0.07, peak: 30 })).toBeCloseTo(0.2, 6);
    expect(landingDip({ since: 0.2, peak: 2 })).toBeLessThan(0.14);
    expect(landingDip({ since: 0.4, peak: 2 })).toBe(0);
  });
});

describe('shorter', () => {
  it('turns the short way round', () => {
    expect(shorter(1.5 * Math.PI)).toBeCloseTo(-0.5 * Math.PI, 9);
    expect(shorter(-1.5 * Math.PI)).toBeCloseTo(0.5 * Math.PI, 9);
    expect(shorter(1)).toBe(1);
  });
});
