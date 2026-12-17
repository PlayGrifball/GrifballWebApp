import { animationLayers, ClipFacts, ClipLayer, directionOf, Motion, nearestDirections, strideCycles, strideLength, swingShown, thrustSeconds, heldClassOf, weaponClassOf } from './replayAnimation';

const whole = (duration: number, speed = 0): ClipFacts => ({ duration, speed, replacement: false });
const over = (duration: number): ClipFacts => ({ duration, speed: 0, replacement: true });

describe('animationLayers', () => {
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
  const still: Motion = { seconds: 12, cycles: 0, speed: 0, direction: 0, height: 0, swing: null, jump: null, thrust: null };
  const layers = (motion: Partial<Motion>, from = facts) => animationLayers('hammer', from, { ...still, ...motion });
  /** A swing `since` seconds ago, made standing on the floor unless said otherwise. */
  const swung = (since: number, height = 0, speed = 0) => ({ since, height, speed });
  const weights = (found: ClipLayer[]) => Object.fromEntries(found.map(l => [l.clip.split(':')[2], Math.round(l.weight * 100) / 100]));

  it('stands a player who is not moving, as far into the idle as the film is', () => {
    expect(layers({})).toEqual([{ clip: 'combat:hammer:idle', weight: 1, time: 2, replacement: false }]);
  });

  it('runs a player the way they go, each clip as far through its stride as the strides they have taken', () => {
    const [run] = layers({ speed: 6, cycles: 1.875 });

    // Seven eighths of the way through a stride of 0.8 s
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
    const standing = layers({ swing: swung(0.5) });
    expect(standing.map(l => l.clip)).toEqual(['combat:hammer:idle', 'combat:hammer:melee_lunge']);
    expect(standing[1]).toEqual({ clip: 'combat:hammer:melee_lunge', weight: 1, time: 0.5, replacement: true });
    expect(layers({ swing: swung(0.5, 0, 6), speed: 6 }).at(-1)!.clip).toBe('combat:hammer:melee_lunge_unaimed');
    expect(layers({ swing: swung(0.5, 2), height: 2 }).at(-1)!.clip).toBe('combat:hammer:melee_lunge_airborne');
    // It comes in at once and goes out over its last moments
    expect(layers({ swing: swung(0.04) }).at(-1)!.weight).toBeCloseTo(0.5, 6);
    expect(layers({ swing: swung(swingShown - 0.15) }).at(-1)!.weight).toBeCloseTo(0.5, 6);
    expect(layers({ swing: swung(swingShown) }).map(l => l.clip)).toEqual(['combat:hammer:idle']);
    // One the film has ahead of this moment (a replay scrubbed back) is not shown, nor one just begun
    expect(layers({ swing: swung(-0.1) }).map(l => l.clip)).toEqual(['combat:hammer:idle']);
    expect(layers({ swing: swung(0) }).map(l => l.clip)).toEqual(['combat:hammer:idle']);
  });

  it('keeps the swing clip it began with, whatever the player does after', () => {
    // Swung in the air and since landed: still the airborne swing, not the standing one
    expect(layers({ swing: swung(0.5, 2), height: 0 }).at(-1)!.clip).toBe('combat:hammer:melee_lunge_airborne');
    // Swung on the run and since stopped; swung standing and since off at a run
    expect(layers({ swing: swung(0.5, 0, 6), speed: 0 }).at(-1)!.clip).toBe('combat:hammer:melee_lunge_unaimed');
    expect(layers({ swing: swung(0.5), speed: 6, height: 2 }).at(-1)!.clip).toBe('combat:hammer:melee_lunge');
  });

  it('lets a swing go by its clip\'s own end when that is sooner than a swing is shown', () => {
    const short = new Map<string, ClipFacts>([['combat:hammer:idle', whole(5)], ['combat:hammer:melee_strike_1', over(1)]]);

    // A second long: going out over its last 0.3 s, and gone at its end (never held on its last frame)
    expect(layers({ swing: swung(0.85) }, short).at(-1)!.weight).toBeCloseTo(0.5, 6);
    expect(layers({ swing: swung(1) }, short).map(l => l.clip)).toEqual(['combat:hammer:idle']);
    // Shorter than it takes to come and go: half its length each
    short.set('combat:hammer:melee_strike_1', over(0.2));
    expect(layers({ swing: swung(0.15) }, short).at(-1)!.weight).toBeCloseTo(0.5, 6);
  });

  it('plays every moving clip at the one phase, so those blended step together', () => {
    // Between a walk and a run, and between ahead and ahead-left (which has no walk: its run stands in), a quarter of the way through a stride
    const found = layers({ speed: 4.4, direction: 22.5, cycles: 3.25 });

    expect(weights(found)).toEqual({ locomote_run_front: 0.25, locomote_walk_front: 0.25, locomote_run_frontleft: 0.5 });
    for (const layer of found)
      expect(layer.time / facts.get(layer.clip)!.duration).withContext(layer.clip).toBeCloseTo(0.25, 6);
  });

  it('eases a sprint in as the way they go comes round to ahead', () => {
    expect(weights(layers({ speed: 9, direction: 30 }))).toEqual({ move_front_fast: 1 });
    expect(weights(layers({ speed: 9, direction: -35 }))['move_front_fast']).toBeCloseTo(0.5, 6);
    expect(weights(layers({ speed: 9, direction: 40 }))['move_front_fast']).toBeUndefined();
  });

  it('has another clip stand in for one the file lacks, so the pose is always whole', () => {
    const total = (found: ClipLayer[]) => found.filter(l => !l.replacement).reduce((sum, l) => sum + l.weight, 0);
    const without = (...clips: string[]) => new Map([...facts].filter(([name]) => !clips.some(clip => name.endsWith(clip))));

    // No sprint: the run ahead; no run that way: the walk that way, or the clips ahead
    expect(weights(layers({ speed: 9 }, without('move_front_fast')))).toEqual({ locomote_run_front: 1 });
    expect(weights(layers({ speed: 6, direction: 180 }))).toEqual({ locomote_run_front: 1 });
    expect(weights(layers({ speed: 2, direction: 90 }))).toEqual({ locomote_run_left: 1 });
    expect(weights(layers({ speed: 2, direction: 180 }))).toEqual({ locomote_walk_front: 1 });
    // Nothing for the air or a thrust: the idle, at the film's own time
    expect(layers({ height: 2, jump: 0.4 }, without('airborne_arc'))).toEqual([{ clip: 'combat:hammer:idle', weight: 1, time: 2, replacement: false }]);
    expect(weights(layers({ thrust: 0.1 }, without('dodge_front')))).toEqual({ idle: 1 });
    // Whatever is missing, what plays adds up to the whole pose
    const sparse = without('move_front_fast', 'airborne_arc', 'locomote_run_left', 'dodge_left');
    for (const speed of [0, 0.8, 2, 4.4, 6, 7.6, 9])
      for (const direction of [0, 35, 60, 90, 135, -100])
        for (const [height, thrust] of [[0, null], [0.4, null], [2, null], [0, 0.5]] as const)
          expect(total(layers({ speed, direction, height, thrust }, sparse))).withContext(`${speed} m/s, ${direction} degrees, ${height} m up`).toBeCloseTo(1, 6);
    // A file with no whole-body clip at all poses nothing
    expect(layers({ speed: 6 }, new Map([['combat:hammer:melee_lunge', over(3.9)]]))).toEqual([]);
  });

  it('holds a clip of a single pose at its start', () => {
    expect(layers({}, new Map([['combat:hammer:idle', whole(0)]]))).toEqual([{ clip: 'combat:hammer:idle', weight: 1, time: 0, replacement: false }]);
  });

  it('makes do with the clips a weapon class has', () => {
    const ball = new Map<string, ClipFacts>([['combat:ball:idle', whole(4)], ['combat:ball:melee_strike_1', over(1)]]);

    // The ball has no lunge: its own strike; and no run that way: nothing for the mixer to share out but what is there
    expect(animationLayers('ball', ball, { ...still, swing: swung(0.2) }).map(l => l.clip)).toEqual(['combat:ball:idle', 'combat:ball:melee_strike_1']);
    expect(animationLayers('ball', ball, { ...still, speed: 6 })).toEqual([{ clip: 'combat:ball:idle', weight: 1, time: 0, replacement: false }]);
    expect(layers({ swing: swung(0.2) }, new Map([['combat:hammer:idle', whole(4)]])).map(l => l.clip)).toEqual(['combat:hammer:idle']);
  });
});

describe('strideCycles', () => {
  const facts = new Map<string, ClipFacts>([
    ['combat:hammer:locomote_walk_front', whole(1, 3)],
    ['combat:hammer:locomote_run_front', whole(0.8, 6)],
    ['combat:hammer:locomote_run_left', whole(0.8, 5)],
  ]);

  it('counts the strides the clips playing take over each stretch of a life', () => {
    // A second standing, a second at the walk's 3 m/s, two at the run's 6 m/s, then one to the left at its run's 5 m/s
    const path = { t: [0, 60, 120, 240, 300], x: [0, 0, 3, 15, 15], y: [0, 0, 0, 0, 5], yaw: [0, 0, 0, 0, 0] };

    const cycles = strideCycles(path, 60, 1, 'hammer', facts);

    // The walk's stride is 3 m and the run's 4.8 m: one stride, then 12 m of run; the run to the left strides 4 m
    expect([...cycles].map(c => Math.round(c * 1000) / 1000)).toEqual([0, 0, 1, 3.5, 4.75]);
  });

  it('never runs backward, and goes on smoothly as a walk becomes a run', () => {
    // Faster and faster along +x, a sample every tenth of a second
    const t = Array.from({ length: 20 }, (_, i) => i * 6);
    const x = t.map((_, i) => 0.02 * i * i);
    const cycles = strideCycles({ t, x, y: t.map(() => 0), yaw: null }, 60, 1, 'hammer', facts);

    for (let i = 1; i < cycles.length; i++) {
      const stride = cycles[i] - cycles[i - 1];
      // Between the run's cadence and the walk's at most: never the leap a stride worked out from all the ground covered makes
      expect(stride).withContext(`sample ${i}`).toBeGreaterThan(0);
      expect(stride).withContext(`sample ${i}`).toBeLessThan(0.2);
    }
  });

  it('reads a path in the film\'s units, and one with no aim as going ahead', () => {
    // 6 m a second, in feet, to the film's +y: with no aim, taken as ahead
    const path = { t: [0, 60], x: [0, 0], y: [0, 6 / 0.3048], yaw: null };

    expect(strideCycles(path, 60, 1 / 0.3048, 'hammer', facts)[1]).toBeCloseTo(6 / 4.8, 6);
  });

  it('takes a clip the file gives no speed as made for the speed it is played at, and counts none without a clip', () => {
    const unsped = new Map([['combat:hammer:locomote_run_front', whole(0.8)]]);
    const path = { t: [0, 120], x: [0, 14], y: [0, 0], yaw: null };

    // Two seconds of a clip 0.8 s long
    expect(strideCycles(path, 60, 1, 'hammer', unsped)[1]).toBeCloseTo(2.5, 6);
    expect(strideLength('hammer', unsped, 7, 0)).toBeCloseTo(5.6, 6);
    expect(strideCycles(path, 60, 1, 'hammer', new Map())[1]).toBe(0);
    // Two samples on one tick are no time to stride in
    expect(strideCycles({ ...path, t: [0, 0] }, 60, 1, 'hammer', facts)[1]).toBe(0);
  });
});

describe('directionOf', () => {
  it('is the way they go against the way they face, in degrees to their left', () => {
    expect(directionOf(Math.PI / 2, 0)).toBeCloseTo(90, 6);
    expect(directionOf(0, Math.PI / 2)).toBeCloseTo(-90, 6);
    // Across the half turn: the short way round
    expect(directionOf(-3, 3)).toBeCloseTo(360 - (6 * 180) / Math.PI, 6);
    expect(directionOf(3, -3)).toBeCloseTo((6 * 180) / Math.PI - 360, 6);
  });

  it('is ahead when the film tells no course or no aim', () => {
    expect([directionOf(null, 1), directionOf(1, null)]).toEqual([0, 0]);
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

describe('heldClassOf', () => {
  it('is nothing for the ball\'s carrier, whatever weapon the film names, and for empty hands', () => {
    expect(heldClassOf('Gravity Hammer', true)).toBe('none');
    expect(heldClassOf('Generic Ball', false)).toBe('none');
    expect(heldClassOf(null, false)).toBe('none');
  });

  it('is the hammer for a hammer and the sword for a sword, and nothing for a weapon Grifball does not have', () => {
    expect(heldClassOf('Gravity Hammer', false)).toBe('hammer');
    expect(heldClassOf('Energy Sword', false)).toBe('sword');
    expect(heldClassOf('MA40 Assault Rifle', false)).toBe('none');
  });
});
