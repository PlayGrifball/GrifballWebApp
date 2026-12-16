import { animationLayers, ClipFacts, ClipLayer, Motion, nearestDirections, swingShown, thrustSeconds, weaponClassOf } from './replayAnimation';

describe('animationLayers', () => {
  const whole = (duration: number, speed = 0): ClipFacts => ({ duration, speed, replacement: false });
  const over = (duration: number): ClipFacts => ({ duration, speed: 0, replacement: true });
  const facts = new Map<string, ClipFacts>([
    ['combat:hammer:idle', whole(5)],
    ['combat:hammer:locomote_run_front', whole(0.8, 6)],
    ['combat:hammer:locomote_run_left', whole(0.8, 5.5)],
    ['combat:hammer:locomote_run_frontleft', whole(0.8, 6)],
    ['combat:hammer:locomote_walk_front', whole(1, 3)],
    ['sprint:hammer:move_front_fast', whole(0.6, 9)],
    ['combat:hammer:airborne_arc', whole(3)],
    ['combat:hammer:dodge_front', whole(0.63)],
    ['combat:hammer:dodge_left', whole(0.63)],
    ['combat:hammer:dodge_right', whole(0.63)],
    ['combat:hammer:dodge_back', whole(0.63)],
    ['combat:hammer:melee_lunge', over(3.9)],
    ['combat:hammer:melee_lunge_unaimed', over(3.9)],
    ['combat:hammer:melee_lunge_airborne', over(3.9)],
  ]);
  const still: Motion = { seconds: 12, walked: 0, speed: 0, direction: 0, height: 0, swing: null, jump: null, thrust: null };
  const layers = (motion: Partial<Motion>, from = facts) => animationLayers('hammer', from, { ...still, ...motion });
  const weights = (found: ClipLayer[]) => Object.fromEntries(found.map(l => [l.clip.split(':')[2], Math.round(l.weight * 100) / 100]));

  it('stands a player who is not moving, as far into the idle as the film is', () => {
    expect(layers({})).toEqual([{ clip: 'combat:hammer:idle', weight: 1, time: 2, replacement: false }]);
  });

  it('runs a player the way they go, each clip as far through its stride as the ground they covered', () => {
    const [run] = layers({ speed: 6, walked: 9 });

    // 9 m at the clip's 6 m/s is 1.5 s of it: 0.7 s into its second turn
    expect(run.clip).toBe('combat:hammer:locomote_run_front');
    expect(run.weight).toBe(1);
    expect(run.time).toBeCloseTo(0.7, 6);
    // Halfway between two of the made directions takes half of each
    expect(weights(layers({ speed: 6, direction: 22.5 }))).toEqual({ locomote_run_front: 0.5, locomote_run_frontleft: 0.5 });
    expect(weights(layers({ speed: 6, direction: 90 }))).toEqual({ locomote_run_left: 1 });
  });

  it('walks at a walk, sprints only straight ahead, and eases between standing and moving', () => {
    expect(weights(layers({ speed: 3 }))).toEqual({ locomote_walk_front: 1 });
    expect(weights(layers({ speed: 9 }))).toEqual({ move_front_fast: 1 });
    // To the side there is no sprint: the fastest run that way
    expect(weights(layers({ speed: 9, direction: 90 }))).toEqual({ locomote_run_left: 1 });
    expect(weights(layers({ speed: 0.8 }))).toEqual({ idle: 0.5, locomote_walk_front: 0.5 });
  });

  it('holds a player in the air in the airborne clip, as long into it as since they jumped', () => {
    expect(layers({ height: 1.5, jump: 0.4, speed: 6 })).toEqual([{ clip: 'combat:hammer:airborne_arc', weight: 1, time: 0.4, replacement: false }]);
    // In the air with no jump to time it by: mid-air
    expect(layers({ height: 1.5 })[0].time).toBeCloseTo(0.9, 6);
    // Never past the clip's end
    expect(layers({ height: 1.5, jump: 2.99 })[0].time).toBeLessThanOrEqual(3);
  });

  it('thrusts the way they go, then gives the clip up', () => {
    expect(weights(layers({ thrust: 0.1, direction: 0, speed: 8 }))).toEqual({ dodge_front: 1 });
    expect(weights(layers({ thrust: 0.1, direction: 100 }))).toEqual({ dodge_left: 1 });
    expect(weights(layers({ thrust: 0.1, direction: -100 }))).toEqual({ dodge_right: 1 });
    expect(weights(layers({ thrust: 0.1, direction: 170 }))).toEqual({ dodge_back: 1 });
    expect(layers({ thrust: 0.1 })[0].time).toBeCloseTo(0.1, 6);
    // Its last moments are shared with what comes next; after it, nothing of it
    expect(weights(layers({ thrust: thrustSeconds - 0.075 }))['dodge_front']).toBeCloseTo(0.5, 2);
    expect(weights(layers({ thrust: thrustSeconds + 0.01 }))).toEqual({ idle: 1 });
  });

  it('swings over what the body is doing: standing, running or in the air', () => {
    const standing = layers({ swing: 0.5 });
    expect(standing.map(l => l.clip)).toEqual(['combat:hammer:idle', 'combat:hammer:melee_lunge']);
    expect(standing[1]).toEqual({ clip: 'combat:hammer:melee_lunge', weight: 1, time: 0.5, replacement: true });
    expect(layers({ swing: 0.5, speed: 6 }).at(-1)!.clip).toBe('combat:hammer:melee_lunge_unaimed');
    expect(layers({ swing: 0.5, height: 2 }).at(-1)!.clip).toBe('combat:hammer:melee_lunge_airborne');
    // It comes in at once and goes out over its last moments
    expect(layers({ swing: 0.04 }).at(-1)!.weight).toBeCloseTo(0.5, 6);
    expect(layers({ swing: swingShown - 0.15 }).at(-1)!.weight).toBeCloseTo(0.5, 6);
    expect(layers({ swing: swingShown }).map(l => l.clip)).toEqual(['combat:hammer:idle']);
  });

  it('keeps a moving clip the file gives no speed for in step with the film instead', () => {
    const [run] = layers({ speed: 6, walked: 9, seconds: 12.5 }, new Map([['combat:hammer:locomote_run_front', whole(0.8)]]));

    expect(run.time).toBeCloseTo(12.5 % 0.8, 6);
  });

  it('holds a clip of a single pose at its start', () => {
    expect(layers({}, new Map([['combat:hammer:idle', whole(0)]]))).toEqual([{ clip: 'combat:hammer:idle', weight: 1, time: 0, replacement: false }]);
  });

  it('makes do with the clips a weapon class has', () => {
    const ball = new Map<string, ClipFacts>([['combat:ball:idle', whole(4)], ['combat:ball:melee_strike_1', over(1)]]);

    // The ball has no lunge: its own strike; and no run that way: nothing for the mixer to share out but what is there
    expect(animationLayers('ball', ball, { ...still, swing: 0.2 }).map(l => l.clip)).toEqual(['combat:ball:idle', 'combat:ball:melee_strike_1']);
    expect(animationLayers('ball', ball, { ...still, speed: 6 })).toEqual([]);
    expect(layers({ swing: 0.2 }, new Map([['combat:hammer:idle', whole(4)]])).map(l => l.clip)).toEqual(['combat:hammer:idle']);
  });
});

describe('nearestDirections', () => {
  it('gives the made direction a player goes, or the two they go between', () => {
    expect(nearestDirections(0)).toEqual([['front', 1]]);
    expect(nearestDirections(180)).toEqual([['back', 1]]);
    expect(nearestDirections(-90)).toEqual([['right', 1]]);
    const [[first, share], [second, rest]] = nearestDirections(-150);
    expect([first, second]).toEqual(['backright', 'back']);
    expect(share).toBeCloseTo(2 / 3, 6);
    expect(rest).toBeCloseTo(1 / 3, 6);
  });
});

describe('weaponClassOf', () => {
  it('is the ball\'s for whoever carries it, the sword\'s for a sword, and the hammer\'s otherwise', () => {
    expect(weaponClassOf('Gravity Hammer', true)).toBe('ball');
    expect(weaponClassOf('Energy Sword', false)).toBe('sword');
    expect(weaponClassOf('Gravity Hammer', false)).toBe('hammer');
    expect(weaponClassOf('MA40 Assault Rifle', false)).toBe('hammer');
    expect(weaponClassOf(null, false)).toBe('hammer');
  });
});
