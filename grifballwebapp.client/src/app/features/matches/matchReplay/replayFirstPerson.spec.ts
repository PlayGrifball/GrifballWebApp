import { FirstPersonClipFacts, FirstPersonMotion, crossfade, firstPersonClassOf, firstPersonLayers, firstPersonMotion, firstPersonWeapon, throwRelease } from './replayFirstPerson';
import { momentsAt, readReplay } from './replayFile';
import { sampleReplayFile } from './replayFile.testing';

const metersPerFoot = 0.3048;

/** A class's first-person clips as the render service names them, each with its length. */
const factsOf = (clips: Record<string, number>, overlays: readonly string[] = ['moving', 'land_soft', 'land_hard']): Map<string, FirstPersonClipFacts> =>
  new Map(Object.entries(clips).map(([clip, duration]) => [clip, { duration, layer: overlays.includes(clip) ? 'overlay' : 'base' }]));
const hammer = factsOf({
  hold: 0, idle: 9, moving: 0.6, sprint_loop: 1.8, melee_strike_1: 3.6, melee_strike_2: 3.6, melee_lunge: 3.6, melee_lunge_airborne: 3.6,
  evade_front: 0.6, evade_left: 0.6, evade_right: 0.6, evade_back: 0.6, land_soft: 1.3, land_hard: 2, ready: 1.4, ready_initial: 2.2,
});
const sword = factsOf({ hold: 0, melee_lunge: 2, melee_lunge_airborne: 2, ready: 1 });
const ball = factsOf({ hold: 0, melee_strike_1: 1.4, throw_weapon: 1.2, ready: 1.1 });

/** A player standing still with nothing happening, `seconds` into the film. */
const still = (more: Partial<FirstPersonMotion> = {}): FirstPersonMotion =>
  ({ seconds: 10, speed: 0, direction: 0, swing: null, thrust: null, landing: null, ready: null, thrown: null, ...more });
/** The layers as clip, weight (to 3 places) and time. */
const shown = (layers: ReturnType<typeof firstPersonLayers>) => layers.map(l => [l.clip, Math.round(l.weight * 1000) / 1000, l.time, l.additive]);

describe('firstPersonLayers', () => {
  it('holds the weapon still when the player stands: the hold pose, not the game\'s raised idle', () => {
    expect(shown(firstPersonLayers('hammer', hammer, still()))).toEqual([['hold', 1, 0, false]]);
    // A file without the hold stands in its idle, where the film is in it
    expect(shown(firstPersonLayers('hammer', factsOf({ idle: 4 }), still({ seconds: 9 })))).toEqual([['idle', 1, 1, false]]);
    expect(firstPersonLayers('hammer', new Map(), still())).toEqual([]);
  });

  it('sways the arms as they walk, by speed, and sprints ahead in place of the hold', () => {
    const walking = firstPersonLayers('hammer', hammer, still({ speed: 3, seconds: 1 }));
    expect(shown(walking)).toEqual([['hold', 1, 0, false], ['moving', 1, 1 % 0.6, true]]);
    const sprinting = shown(firstPersonLayers('hammer', hammer, still({ speed: 9, seconds: 2 })));
    expect(sprinting).toEqual([['sprint_loop', 1, 2 % 1.8, false]]);
    // Halfway into a sprint's speed, half of each; sideways, no sprint at all
    expect(shown(firstPersonLayers('hammer', hammer, still({ speed: 7.6, seconds: 0 })))).toEqual([['hold', 0.5, 0, false], ['sprint_loop', 0.5, 0, false], ['moving', 0.5, 0, true]]);
    expect(shown(firstPersonLayers('hammer', hammer, still({ speed: 9, direction: 90, seconds: 0 })))).toEqual([['hold', 1, 0, false], ['moving', 1, 0, true]]);
    // No sprint clip: they hold the weapon however fast they go
    expect(shown(firstPersonLayers('sword', sword, still({ speed: 9 })))).toEqual([['hold', 1, 0, false]]);
  });

  it('strikes with the hammer and the ball, every other swing the second strike, crossfading in and out', () => {
    const swing = (since: number, count: number) => still({ swing: { since, count, airborne: false } });
    expect(shown(firstPersonLayers('hammer', hammer, swing(1, 1)))).toEqual([['melee_strike_1', 1, 1, false]]);
    expect(shown(firstPersonLayers('hammer', hammer, swing(1, 2)))).toEqual([['melee_strike_2', 1, 1, false]]);
    // Half the crossfade in: half the hold, half the strike
    expect(shown(firstPersonLayers('hammer', hammer, swing(crossfade / 2, 3)))).toEqual([['hold', 0.5, 0, false], ['melee_strike_1', 0.5, crossfade / 2, false]]);
    // At its end it has given way to the hold again
    expect(shown(firstPersonLayers('hammer', hammer, swing(3.6 - crossfade / 2, 1)))).toEqual([['hold', 0.5, 0, false], ['melee_strike_1', 0.5, 3.6 - crossfade / 2, false]]);
    expect(shown(firstPersonLayers('hammer', hammer, swing(3.6, 1)))).toEqual([['hold', 1, 0, false]]);
    // The ball has one strike, swung every time
    expect(shown(firstPersonLayers('ball', ball, swing(0.5, 2)))).toEqual([['melee_strike_1', 1, 0.5, false]]);
  });

  it('lunges with the sword, in the air its airborne lunge', () => {
    expect(shown(firstPersonLayers('sword', sword, still({ swing: { since: 0.5, count: 1, airborne: false } })))).toEqual([['melee_lunge', 1, 0.5, false]]);
    expect(shown(firstPersonLayers('sword', sword, still({ swing: { since: 0.5, count: 2, airborne: true } })))).toEqual([['melee_lunge_airborne', 1, 0.5, false]]);
    expect(shown(firstPersonLayers('sword', factsOf({ hold: 0, melee_lunge: 2 }), still({ swing: { since: 0.5, count: 1, airborne: true } }))))
      .toEqual([['melee_lunge', 1, 0.5, false]]);
  });

  it('lets a newer action take over from an older one as it comes in', () => {
    // A strike, then a thrust to the left a moment later, a third of the way in
    const layers = shown(firstPersonLayers('hammer', hammer, still({ swing: { since: 1, count: 1, airborne: false }, thrust: { since: crossfade / 3, direction: 90 } })));
    expect(layers).toEqual([['melee_strike_1', 0.667, 1, false], ['evade_left', 0.333, crossfade / 3, false]]);
  });

  it('evades the way the thruster takes them', () => {
    const thrust = (direction: number) => firstPersonLayers('hammer', hammer, still({ thrust: { since: 0.3, direction } })).map(l => l.clip);
    expect([thrust(0), thrust(180), thrust(90), thrust(-90)]).toEqual([['evade_front'], ['evade_back'], ['evade_left'], ['evade_right']]);
  });

  it('draws the weapon when it changes, the first of the life as the game\'s spawn draw', () => {
    expect(shown(firstPersonLayers('hammer', hammer, still({ ready: { since: 0.5, initial: false } })))).toEqual([['ready', 1, 0.5, false]]);
    expect(shown(firstPersonLayers('hammer', hammer, still({ ready: { since: 0.5, initial: true } })))).toEqual([['ready_initial', 1, 0.5, false]]);
    // The ball has no spawn draw: its own draw stands in
    expect(shown(firstPersonLayers('ball', ball, still({ ready: { since: 0.5, initial: true } })))).toEqual([['ready', 1, 0.5, false]]);
    // Long since drawn: holding it
    expect(shown(firstPersonLayers('hammer', hammer, still({ ready: { since: 5, initial: true } })))).toEqual([['hold', 1, 0, false]]);
  });

  it('throws the ball, and lands softly or hard over whatever else they do', () => {
    expect(shown(firstPersonLayers('ball', ball, still({ thrown: 0.5 })))).toEqual([['throw_weapon', 1, 0.5, false]]);
    expect(shown(firstPersonLayers('hammer', hammer, still({ thrown: 0.5 })))).toEqual([['hold', 1, 0, false]]);
    expect(shown(firstPersonLayers('hammer', hammer, still({ landing: { since: 0.5, hard: false } })))).toEqual([['hold', 1, 0, false], ['land_soft', 1, 0.5, true]]);
    expect(shown(firstPersonLayers('hammer', hammer, still({ landing: { since: 0.5, hard: true } })))).toEqual([['hold', 1, 0, false], ['land_hard', 1, 0.5, true]]);
    expect(shown(firstPersonLayers('hammer', hammer, still({ landing: { since: 2, hard: true } })))).toEqual([['hold', 1, 0, false]]);
    expect(shown(firstPersonLayers('sword', sword, still({ landing: { since: 0.5, hard: true } })))).toEqual([['hold', 1, 0, false]]);
  });

  it('keeps the walk\'s sway out of an action', () => {
    expect(shown(firstPersonLayers('hammer', hammer, still({ speed: 3, seconds: 0, swing: { since: 1, count: 1, airborne: false } }))))
      .toEqual([['melee_strike_1', 1, 1, false]]);
  });
});

describe('firstPersonClassOf', () => {
  it('is the ball\'s for its carrier, the sword\'s or the hammer\'s for those, and none for anything else', () => {
    expect(firstPersonClassOf('Gravity Hammer', true)).toBe('ball');
    expect(firstPersonClassOf('Energy Sword', false)).toBe('sword');
    expect(firstPersonClassOf('Gravity Hammer', false)).toBe('hammer');
    expect(firstPersonClassOf('MA40 Assault Rifle', false)).toBeNull();
    expect(firstPersonClassOf(null, false)).toBeNull();
  });
});

describe('firstPersonWeapon', () => {
  it('keeps the ball\'s clips through a throw, as long as the ball\'s throw lasts once its clips have come', () => {
    expect(firstPersonWeapon(still({ thrown: 0.5 }), 'Gravity Hammer', false, 1.2)).toBe('ball');
    expect(firstPersonWeapon(still({ thrown: 1.5 }), 'Gravity Hammer', false, 1.2)).toBe('hammer');
    expect(firstPersonWeapon(still({ thrown: 0.5 }), 'Gravity Hammer', false, undefined)).toBe('hammer');
    expect(firstPersonWeapon(still(), null, false, 1.2)).toBeNull();
  });
});

describe('firstPersonMotion', () => {
  /** Ana with a hammer from tick 600 (her life's start) and a sword from 1000, swinging at 700 and 760 and thrusting at 1000. */
  const acting = () => {
    const file = sampleReplayFile();
    file.weapons = [{ tick: 600, player: 0, weapon: 'MA40 Assault Rifle' }, { tick: 630, player: 0, weapon: 'Gravity Hammer' }, { tick: 1200, player: 0, weapon: 'Energy Sword' }];
    file.actions.melee = [[700, 0], [760, 0], [765, 1]];
    file.actions.thrust = [[1210, 0]];
    file.ball.carries = [];
    return file;
  };
  const motionAt = (file: ReturnType<typeof sampleReplayFile>, tick: number, player = 0) => {
    const replay = readReplay(file);
    const moment = momentsAt(replay, tick).find(m => m.player.id === player)!;
    return firstPersonMotion(replay, moment, tick, metersPerFoot);
  };

  it('counts the player\'s swings this life, so each swing knows which strike it is', () => {
    expect(motionAt(acting(), 730).swing).toEqual({ since: 0.5, count: 1, airborne: false });
    expect(motionAt(acting(), 790).swing).toEqual({ since: 0.5, count: 2, airborne: false });
    expect(motionAt(acting(), 650).swing).toBeNull();
  });

  it('tells a draw from the weapon taken out, the first of the life as the initial one', () => {
    // The rifle is no Grifball weapon: the hammer is the first thing held
    expect(motionAt(acting(), 660).ready).toEqual({ since: 0.5, initial: true });
    expect(motionAt(acting(), 1230).ready).toEqual({ since: 0.5, initial: false });
    expect(motionAt(acting(), 610).ready).toBeNull();
    // The same weapon named again is no draw: held since it was first taken out
    const again = acting();
    again.weapons = [{ tick: 600, player: 0, weapon: 'Gravity Hammer' }, { tick: 630, player: 0, weapon: 'Gravity Hammer' }];
    expect(motionAt(again, 660).ready).toEqual({ since: 1, initial: true });
  });

  it('gives a thrust with the way it goes, and their speed in meters a second', () => {
    const motion = motionAt(acting(), 1240);
    expect(motion.thrust).toEqual({ since: 0.5, direction: jasmine.any(Number) });
    // Ana walks 20 ft in 20 s
    expect(motion.speed).toBeCloseTo(metersPerFoot, 6);
  });

  it('tells a carry that ends in a throw, from shortly before the ball leaves the hand', () => {
    const file = acting();
    file.ball = { carries: [[0, 900, 1000]], loose: [{ from: 1001, at: [10, 0] }] };
    const lead = throwRelease * 60;
    expect(motionAt(file, 1000 - lead)).toEqual(jasmine.objectContaining({ thrown: 0 }));
    expect(motionAt(file, 1030).thrown).toBeCloseTo(throwRelease + 0.5, 6);
    expect(motionAt(file, 900).thrown).toBeNull();
    // A thrower who dies as the ball goes did not throw it
    const died = acting();
    died.ball = file.ball;
    died.lives[0].death = 1003;
    expect(motionAt(died, 1030).thrown).toBeNull();
    // A score (the ball put back loose at once) is no throw
    expect(motionAt(sampleReplayFile(), 1090).thrown).toBeNull();
  });

  it('draws the ball when it is taken', () => {
    const file = acting();
    file.ball = { carries: [[0, 900, 1000]], loose: [] };
    expect(motionAt(file, 930).ready).toEqual({ since: 0.5, initial: false });
    // Let go of, the hammer is drawn again
    expect(motionAt(file, 1031).ready).toEqual({ since: 0.5, initial: false });
  });

  it('finds a landing in the height they fall from, hard from high up', () => {
    const file = acting();
    // Ana jumps from tick 700, 13 ft (4 m) up at 730, down at 760; 3 ft up at 910, down at 920 (a level held 20 ticks would be stood on)
    file.lives[0] = {
      player: 0, t: [600, 100, 10, 10, 10, 10, 10, 10, 140, 10, 10, 300], x: Array(12).fill(0), y: Array(12).fill(0),
      z: [9500, 0, 100, 100, 60, -60, -100, -100, 0, 60, -60, 0],
    };
    expect(motionAt(file, 790).landing).toEqual({ since: 0.5, hard: true });
    expect(motionAt(file, 950).landing).toEqual({ since: 0.5, hard: false });
    // Standing again by the next samples, the last landing is still the one found
    expect(motionAt(file, 905).landing!.since).toBeCloseTo(145 / 60, 6);
    expect(motionAt(file, 650).landing).toBeNull();
  });
});
