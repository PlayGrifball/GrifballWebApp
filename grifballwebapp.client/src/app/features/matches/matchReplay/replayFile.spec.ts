import { carrierAt, clock, lifeAt, looseBallAt, momentsAt, readReplay, recentKills, scoreAt } from './replayFile';
import { sampleReplayFile } from './replayFile.testing';

describe('replayFile', () => {
  const replay = readReplay(sampleReplayFile());

  it('refuses a file in a format it does not read', () => {
    expect(() => readReplay(sampleReplayFile({ format: 2 }))).toThrowError(/format 2/);
  });

  it('reads the match, its players by team then name, and leaves out whoever was on no team', () => {
    expect([replay.tickRate, replay.start, replay.end, replay.level]).toEqual([60, 600, 1800, 'fo11_blank']);
    expect(replay.bounds).toEqual({ minX: -150, minY: -110, maxX: 150, maxY: 110 });
    expect(replay.players.map(p => [p.name, p.team, p.xuid])).toEqual([['Ana', 0, '1'], ['Bo', 1, '2']]);
  });

  it('turns a life\'s columns of changes into feet, ticks and radians, and drops a life of one sample', () => {
    const [ana, bo] = replay.players;
    expect(ana.lives).toHaveSize(1);
    expect([...ana.lives[0].t]).toEqual([600, 1800]);
    expect([...ana.lives[0].x]).toEqual([-10, 10]);
    expect([...ana.lives[0].z!]).toEqual([475, 475]);
    expect(ana.lives[0].yaw![1]).toBeCloseTo(1.57, 2);
    // Bo's film has no heights or aim; his lives come in order
    expect(bo.lives.map(l => [l.t[0], l.death, l.z, l.yaw])).toEqual([[600, 1200, null, null], [1500, undefined, null, null]]);
  });

  it('finds each team\'s end from where its players first stand', () => {
    // Ana (team 0) starts at -10 ft and Bo (team 1) at 5 ft
    expect(replay.lowEnd).toBe(0);
    const swapped = sampleReplayFile();
    swapped.players[0].team = 0;
    swapped.players[1].team = 1;
    expect(readReplay(swapped).lowEnd).toBe(1);
    // One team alone tells nothing
    expect(readReplay(sampleReplayFile({ lives: sampleReplayFile().lives.filter(l => l.player === 0) })).lowEnd).toBeNull();
  });

  it('names a player the file gives no name', () => {
    const file = sampleReplayFile();
    file.players[1] = { id: 0, team: 0 };
    expect(readReplay(file).players[0].name).toBe('Player 1');
  });

  it('starts at the film\'s first tick when the file names no match start, and keeps a loose ball to the end', () => {
    const file = sampleReplayFile();
    delete file.film.match_start;
    delete file.map.level;
    const read = readReplay(file);
    expect([read.start, read.level]).toEqual([0, null]);
    expect(read.loose[1]).toEqual({ from: 1101, to: 1800, x: 100, y: 0 });
  });

  it('puts a player on the line between two samples, turning the shorter way', () => {
    const [ana] = momentsAt(replay, 1200);
    expect([ana.player.name, ana.x, ana.y, ana.z]).toEqual(['Ana', 0, 0, 475]);
    expect(ana.yaw).toBeCloseTo(0.785, 3);

    const file = sampleReplayFile();
    // From just short of a half turn one way to just short of it the other: through the half turn, not back through 0
    file.lives[0].yaw = [600, -600];
    const turning = momentsAt(readReplay(file), 1200)[0];
    expect(Math.abs(turning.yaw!)).toBeGreaterThan(3);
    // And the same the other way round
    file.lives[0].yaw = [-600, 600];
    expect(Math.abs(momentsAt(readReplay(file), 1200)[0].yaw!)).toBeGreaterThan(3);
  });

  it('tells which way a player is moving, and that one who only drifts is standing', () => {
    // Ana crosses 20 feet in 20 seconds: a foot a second is standing, not a heading
    expect(momentsAt(replay, 1200)[0].heading).toBeNull();
    // At a life's last sample there is no next one to be moving toward
    expect(momentsAt(replay, 1800)[0].heading).toBeNull();

    const file = sampleReplayFile();
    // 120 feet along the court and as far across it, in the same 20 seconds: toward +x and +y alike
    file.lives[0].x = [-200, 2400];
    file.lives[0].y = [0, 2400];
    expect(momentsAt(readReplay(file), 1200)[0].heading).toBeCloseTo(Math.PI / 4, 5);
    // Back the way they came
    file.lives[0].x = [2200, -2400];
    file.lives[0].y = [0, 0];
    expect(momentsAt(readReplay(file), 1200)[0].heading).toBeCloseTo(Math.PI, 5);
  });

  it('shows only who is alive: nobody before their first life, between lives or after their last sample', () => {
    expect(momentsAt(replay, 100)).toEqual([]);
    expect(momentsAt(replay, 1300).map(m => m.player.name)).toEqual(['Ana']);
    expect(momentsAt(replay, 1600).map(m => [m.player.name, m.x, m.y, m.z, m.yaw])).toContain(['Bo', 40, 20, null, null]);
    expect(lifeAt(replay.players[1], 1300)).toBeNull();
    expect(lifeAt(replay.players[1], 1500)).toBe(replay.players[1].lives[1]);
    expect(lifeAt(replay.players[1], 1900)).toBeNull();
    // On a life's last sample there is nothing after it to head for
    expect(momentsAt(replay, 1800).find(m => m.player.name === 'Ana')!.x).toBe(10);
  });

  it('knows who has the ball, and where it lies when nobody does', () => {
    expect([carrierAt(replay, 899), carrierAt(replay, 900), carrierAt(replay, 1100), carrierAt(replay, 1101)]).toEqual([null, 0, 0, null]);
    expect(momentsAt(replay, 1000).map(m => m.hasBall)).toEqual([true, false]);
    expect(looseBallAt(replay, 300)).toEqual({ x: 0, y: 0 });
    expect(looseBallAt(replay, 1000)).toBeNull();
    expect(looseBallAt(replay, 1500)).toEqual({ x: 100, y: 0 });
  });

  it('gives the score as it stood', () => {
    expect([scoreAt(replay, 0, 1099), scoreAt(replay, 0, 1100), scoreAt(replay, 1, 1800)]).toEqual([0, 1, 0]);
  });

  it('lists the kills of the last seconds, newest first', () => {
    expect(recentKills(replay, 1750, 10).map(k => k.tick)).toEqual([1700, 1200]);
    expect(recentKills(replay, 1750, 5).map(k => k.tick)).toEqual([1700]);
    expect(recentKills(replay, 1199, 10)).toEqual([]);
  });

  it('tells the time into the match as m:ss', () => {
    expect([clock(replay, 0), clock(replay, 600), clock(replay, 1259), clock(replay, 600 + 75 * 60)]).toEqual(['0:00', '0:00', '0:10', '1:15']);
  });
});
