import { blowOf, deathAt, struckFrom } from './replayDeath';
import { readReplay, ReplayFile } from './replayFile';
import { sampleReplayFile } from './replayFile.testing';

const meters = 0.3048;
/** Bo (player 1) dies at tick 1200 at (5, 5) feet; Ana (player 0) is then at (0, 0), and he lives again from tick 1500. */
const read = (over: Partial<ReplayFile> = {}) => readReplay(sampleReplayFile(over));
const bo = (replay: ReturnType<typeof read>) => replay.players.find(p => p.id === 1)!;

describe('deathAt', () => {
  it('tells of the body from the death to the tick its player lives again', () => {
    const file = sampleReplayFile();
    // Back after the four seconds of the game
    file.lives[2].t = [1443, 300];
    const replay = readReplay(file);

    expect(deathAt(replay, bo(replay), 1200)).toBeNull();
    const death = deathAt(replay, bo(replay), 1201)!;
    expect([death.tick, death.until, death.kill!.killer]).toEqual([1200, 1443, 0]);
    expect(deathAt(replay, bo(replay), 1442)).toEqual(death);
    expect(deathAt(replay, bo(replay), 1443)).toBeNull();
    expect(deathAt(replay, bo(replay), 700)).toBeNull();
    expect(deathAt(replay, bo(replay), 500)).toBeNull();
  });

  it('lets a body lie as long as the game does when no life follows, or another round\'s', () => {
    const file = sampleReplayFile({ kills: [] });
    file.lives.splice(2, 1);
    const replay = readReplay(file);

    const death = deathAt(replay, bo(replay), 1300)!;
    expect(death.until).toBe(1443);
    expect(death.kill).toBeNull();
    // Someone who lives on to the film's end left no body
    expect(deathAt(replay, replay.players.find(p => p.id === 0)!, 1800)).toBeNull();
  });
});

describe('blowOf', () => {
  const blow = (kill: Partial<ReplayFile['kills'][number]>) => {
    const replay = read({ kills: [{ tick: 1200, victim: 1, killer: 0, cause: 'world', weapon: 'Gravity Hammer', ...kill }] });
    return blowOf(replay, deathAt(replay, bo(replay), 1201)!, meters);
  };
  const level = ({ push }: ReturnType<typeof blow>) => Math.hypot(push[0], push[2]);

  it('throws a body straight away from the hammer whose blast it was, turning over the way it goes', () => {
    const { push, spin } = blow({});

    // From (0, 0) to (5, 5) feet; the film's +y is the scene's -z. 2.2 m away: the measured 16.6 - 0.6 a meter
    expect(push[0]).toBeCloseTo(-push[2], 9);
    expect(push[0]).toBeGreaterThan(0);
    expect(level({ push, spin })).toBeCloseTo(16.6 - 0.6 * Math.hypot(5, 5) * meters, 6);
    expect(push[1]).toBeGreaterThan(1.5);
    expect(spin[0] * push[0] + spin[2] * push[2]).toBeCloseTo(0, 9);
  });

  it('is the same every time for a death', () => {
    expect(blow({})).toEqual(blow({}));
  });

  it('throws less by a hammer\'s hit, and fells by a sword or the ball', () => {
    const [blast, hit, sword, ball] = [{}, { cause: 'weapon' }, { cause: 'melee', weapon: 'Energy Sword' }, { cause: 'melee', weapon: 'Generic Ball' }].map(kill => level(blow(kill)));

    expect(blast).toBeGreaterThan(hit);
    expect(hit).toBeGreaterThan(sword);
    expect(sword).toBeGreaterThan(ball);
    expect(level(blow({ cause: undefined, weapon: undefined }))).toBe(ball);
  });

  it('gives nothing to one nobody killed, or whose killer the film has nowhere', () => {
    const none = { push: [0, 0, 0], spin: [0, 0, 0] };
    expect(blow({ killer: undefined }) as unknown).toEqual(none);
    expect(blow({ killer: 1 }) as unknown).toEqual(none);
    expect(blow({ killer: 9 }) as unknown).toEqual(none);
  });

  it('goes the way the killer looks when they stood on the same spot', () => {
    const file = sampleReplayFile();
    file.lives[0] = { player: 0, t: [600, 1200], x: [100, 0], y: [100, 0], yaw: [0, 0] };
    const replay = readReplay(file);
    const { push } = blowOf(replay, deathAt(replay, bo(replay), 1201)!, meters);

    expect(push[0]).toBeCloseTo(16.6, 6);
    expect(push[2]).toBeCloseTo(0, 6);
  });
});

describe('struckFrom', () => {
  const by = (kill: Partial<ReplayFile['kills'][number]>) => {
    const replay = read({ kills: [{ tick: 1200, victim: 1, killer: 0, cause: 'melee', weapon: 'Gravity Hammer', ...kill }] });
    return struckFrom(replay, deathAt(replay, bo(replay), 1201)!, meters);
  };

  it('tells a direct hit and its way by the film\'s own word, and a hammer\'s blast is none', () => {
    expect(by({})!.weapon).toBe('hammer');
    expect(by({ cause: 'weapon' })!.weapon).toBe('hammer');
    expect(by({ weapon: 'Energy Sword' })!.weapon).toBe('other');
    expect(by({ weapon: undefined })!.weapon).toBe('other');
    expect(by({})!.way[0]).toBeCloseTo(-by({})!.way[1], 9);
    expect(by({ cause: 'world' })).toBeNull();
    expect(by({ killer: undefined })).toBeNull();
  });
});
