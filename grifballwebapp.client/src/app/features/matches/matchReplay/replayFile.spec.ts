import { carrierAt, clock, lifeAt, looseBallAt, momentsAt, readReplay, recentKills, boardScoreAt, scoreAt } from './replayFile';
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
    expect(read.loose[1]).toEqual({ from: 1101, to: 1800, x: 100, y: 0, path: null, turns: null });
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

  it('tells the course of a player however slowly they go, and none for one who does not move', () => {
    // Ana's foot a second along +x is no heading to face, but it is the way her legs go
    expect(momentsAt(replay, 1200)[0].course).toBe(0);
    // Bo stands; and at a life's last sample there is no next one to go toward
    expect(momentsAt(replay, 1000)[1].course).toBeNull();
    expect(momentsAt(replay, 1800)[0].course).toBeNull();
  });

  describe('heights', () => {
  it('has whoever comes onto the court just after the match starts stand at their spawn from its first moment', () => {
    const file = sampleReplayFile(), start = 588;
    // Ana and Bo come 12 ticks in, as the film has them
    const replay = readReplay({ ...file, film: { ...file.film, match_start: start } });
    const [first, then] = [start, 600].map(tick => momentsAt(replay, tick));

    expect(first.map(moment => moment.player.name)).toEqual(['Ana', 'Bo']);
    for (const [i, moment] of first.entries()) {
      expect([moment.x, moment.y, moment.z, moment.yaw, moment.speed]).toEqual([then[i].x, then[i].y, then[i].z, then[i].yaw, 0]);
    }
    // As the film has them from there on
    expect(momentsAt(replay, 900).map(({ x, y, walked }) => [x, y, walked])).toEqual(momentsAt(readReplay(file), 900).map(({ x, y, walked }) => [x, y, walked]));
    // Who comes later is not there before
    const late = readReplay({ ...file, film: { ...file.film, match_start: 600 - 3 * file.film.tick_rate } });
    expect(momentsAt(late, late.start)).toEqual([]);
  });

    /**
     * Ana stands on the floor at 500 ft, jumps 8 ft at tick 900 and is down by 920, then at 1260 steps up onto a part
     * raised 6 ft and stays there. Bo stands in a pit at 480 ft, the film's lowest point.
     */
    const pitted = () => {
      const file = sampleReplayFile();
      file.bounds = [-150, -110, 480, 150, 110, 530];
      file.lives[0] = { player: 0, t: [600, 300, 10, 10, 340, 10, 10, 520], x: [0, 0, 0, 0, 0, 0, 0, 0], y: [0, 0, 0, 0, 0, 0, 0, 0], z: [10000, 0, 160, -160, 0, 60, 60, 0] };
      file.lives[1] = { ...file.lives[1], z: [9600, 0] };
      return file;
    };
    const ana = (file: ReturnType<typeof sampleReplayFile>, tick: number) => momentsAt(readReplay(file), tick)[0];

    it('measures a player from where they themselves stand, not from the film\'s lowest point', () => {
      const file = pitted();

      // Bo in his pit does not put Ana in the air: she is on her own floor
      expect(ana(file, 700).height).toBe(0);
      expect(momentsAt(readReplay(file), 700)[1].height).toBe(0);
      // Through her jump she is: 8 ft up at its top, halfway there on the way
      expect(ana(file, 910).height).toBeCloseTo(8, 6);
      expect(ana(file, 905).height).toBeCloseTo(4, 6);
      expect(ana(file, 1000).height).toBe(0);
    });

    it('stands a player on a raised part once they are on it', () => {
      const file = pitted();

      // On the way up she is between the two levels, nearer neither than 3 ft; once up, she stands
      expect(ana(file, 1270).height).toBeCloseTo(3, 6);
      expect(ana(file, 1280).height).toBe(0);
      expect(ana(file, 1700).height).toBe(0);
    });

    it('takes the floor as the height the players stand at most', () => {
      // Ana's 640 ticks at 500 ft outweigh Bo's 600 in the pit and her 520 on the raised part
      expect(readReplay(pitted()).floor).toBe(500);
      // A film with no heights has only its lowest point to go by
      expect(readReplay(sampleReplayFile({ lives: sampleReplayFile().lives.filter(l => l.player === 1) })).floor).toBe(475);
    });

    it('measures a life never stood still in from its own lowest point', () => {
      const file = pitted();
      file.lives[0] = { player: 0, t: [600, 10, 10], x: [0, 0, 0], y: [0, 0, 0], z: [10000, 80, -40] };

      expect([600, 610, 620].map(tick => Math.round(ana(file, tick).height * 1e6) / 1e6)).toEqual([0, 4, 2]);
    });

    it('gives a player the film has no heights for none', () => {
      expect(momentsAt(replay, 1000).map(m => m.height)).toEqual([0, 0]);
    });
  });

  it('tells what a player was doing as they swung, whatever they have done since', () => {
    const file = sampleReplayFile();
    // Ana runs 12 ft a second along +x until tick 900 and then stands; she is 8 ft up at tick 890. She swings at 890, and at 590 (before this life)
    file.lives[0] = { player: 0, t: [600, 280, 10, 10, 900], x: [0, 1120, 40, 40, 0], y: [0, 0, 0, 0, 0], z: [10000, 0, 160, -160, 0] };
    file.actions.melee = [[890, 0]];
    const swinging = readReplay(file);

    const [ana] = momentsAt(swinging, 950);

    expect(ana.speed).toBe(0);
    expect(ana.height).toBe(0);
    expect(ana.swung!.since).toBeCloseTo(1, 6);
    expect(ana.swung!.height).toBeCloseTo(8, 6);
    expect(ana.swung!.speed).toBeCloseTo(12, 6);
    expect(momentsAt(swinging, 800)[0].swung).toBeNull();
    // A swing from before this life began is read at the life's first moment
    file.actions.melee = [[590, 0]];
    const early = momentsAt(readReplay(file), 620)[0].swung!;
    expect([early.since, early.height, Math.round(early.speed * 1e6) / 1e6]).toEqual([0.5, 0, 12]);
  });

  it('tells which life a moment is in, and how far into its samples', () => {
    const [ana] = momentsAt(replay, 900);

    expect(ana.life).toBe(replay.players[0].lives[0]);
    expect(ana.sample).toBeCloseTo(0.25, 6);
  });

it('tells how far a player has gone this life, how fast, and how long since they swung', () => {
    const file = sampleReplayFile();
    // Ana swings at tick 1170 and 1190 (Bo at 1195); her path turns a corner: 6 ft along x, then 8 ft along y
    file.actions.melee = [[1190, 0], [1170, 0], [1195, 1], [900, 0]];
    file.lives[0] = { player: 0, t: [600, 600, 600], x: [0, 120, 0], y: [0, 0, 160] };
    const swinging = readReplay(file);

    const [ana] = momentsAt(swinging, 1500);
    expect(ana.walked).toBeCloseTo(6 + 4, 6);
    // 8 ft in 10 seconds
    expect(ana.speed).toBeCloseTo(0.8, 6);
    expect(ana.swing).toBeNull();
    // The latest of her swings, not Bo's after it
    expect(momentsAt(swinging, 1200)[0].swing).toBeCloseTo(10 / 60, 6);
    expect(momentsAt(swinging, 1180)[0].swing).toBeCloseTo(10 / 60, 6);
    // Three seconds on, it is over; before any, there is none
    expect(momentsAt(swinging, 1190 + 181)[0].swing).toBeNull();
    expect(momentsAt(swinging, 800)[0].swing).toBeNull();
    expect(momentsAt(replay, 1200)[0].swing).toBeNull();
  });

  it('tells how far up or down a player aims, when the film has it', () => {
    const file = sampleReplayFile();
    file.lives[0] = { player: 0, t: [600, 1200], x: [0, 0], y: [0, 0], yaw: [0, 0], pitch: [0, 100] };

    // 100 steps of 0.005 radians, halfway there at tick 1200
    expect(momentsAt(readReplay(file), 1200)[0].pitch).toBeCloseTo(0.25, 6);
    expect(momentsAt(replay, 1200)[0].pitch).toBeNull();
  });

  it('tells how long since a player jumped and thrust, what they hold, and how far into the film it is', () => {
    const file = sampleReplayFile();
    file.actions.jump = [[1100, 0]];
    file.actions.thrust = [[1150, 0], [1000, 1]];
    file.weapons = [{ tick: 900, player: 0, weapon: 'Energy Sword' }, { tick: 600, player: 0, weapon: 'Gravity Hammer' }, { tick: 1300, player: 0 }, { tick: 1500, player: 0, weapon: 'MA40 Assault Rifle' }, { tick: 700, player: 1, weapon: 'Generic Ball' }];
    const acting = readReplay(file);

    const [ana] = momentsAt(acting, 1160);
    expect(ana.jump).toBeCloseTo(1, 6);
    expect(ana.thrust).toBeCloseTo(10 / 60, 6);
    expect(ana.weapon).toBe('Energy Sword');
    expect(ana.seconds).toBeCloseTo(1160 / 60, 6);
    expect(momentsAt(acting, 800)[0].weapon).toBe('Gravity Hammer');
    // Grifball's hands are never empty: where the film says nothing (from tick 1300), a rifle (from 1500) or has not said anything yet, the hammer
    expect(momentsAt(acting, 1400)[0].weapon).toBe('Gravity Hammer');
    expect(momentsAt(acting, 1600)[0].weapon).toBe('Gravity Hammer');
    expect(momentsAt(replay, 1200)[0].weapon).toBe('Gravity Hammer');
    expect(momentsAt(replay, 1200)[0].jump).toBeNull();
  });

  it('leaves what a player holds as the film says it in a match whose weapons are not Grifball\'s', () => {
    const slayer = readReplay(sampleReplayFile({
      weapons: [{ tick: 600, player: 0, weapon: 'BR75' }, { tick: 700, player: 0, weapon: 'Gravity Hammer' }, { tick: 800, player: 0, weapon: 'MA40 Assault Rifle' }, { tick: 900, player: 0 }],
    }));

    expect([650, 750, 850, 1000].map(tick => momentsAt(slayer, tick)[0].weapon)).toEqual(['BR75', 'Gravity Hammer', 'MA40 Assault Rifle', null]);
    // Bo, of whom the film says nothing
    expect(momentsAt(slayer, 650)[1].weapon).toBeNull();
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
    expect(looseBallAt(replay, 300)).toEqual({ x: 0, y: 0, z: null, turn: null });
    expect(looseBallAt(replay, 1000)).toBeNull();
    expect(looseBallAt(replay, 1500)).toEqual({ x: 100, y: 0, z: null, turn: null });
  });

  it('gives the score as it stood', () => {
    expect([scoreAt(replay, 0, 1099), scoreAt(replay, 0, 1100), scoreAt(replay, 1, 1800)]).toEqual([0, 1, 0]);
  });

  it('gives a map\'s scoreboard the score as of the last round\'s start or end, whichever way the replay is moved', () => {
    const sample = sampleReplayFile();
    const board = (score: { teams: number[][], rounds: number[] }, ticks: number[]) => {
      const scored = readReplay({ ...sample, score })!;
      return ticks.map(tick => [0, 1].map(team => boardScoreAt(scored, team, tick)));
    };
    // Two scores in one round: the first redraws nothing, the round ends with the second
    const twice = { teams: [[1000, 0, 1], [1100, 1, 1], [1500, 0, 2]], rounds: [1160] };
    const ticks = [0, 999, 1000, 1099, 1100, 1160, 1499, 1500, 1800];
    const shown = [[0, 0], [0, 0], [0, 0], [0, 0], [1, 1], [1, 1], [1, 1], [2, 1], [2, 1]];
    expect(board(twice, ticks)).toEqual(shown);
    expect(board(twice, [...ticks].reverse())).withContext('scrubbed back').toEqual([...shown].reverse());
    // A score at the very tick a round starts is on the board from that start
    expect(board({ teams: [[1160, 0, 1]], rounds: [1160] }, [1159, 1160])).toEqual([[0, 0], [1, 0]]);
    // The starts in any order: each score is on the board from its own tick, the last of its round
    expect(board({ ...twice, rounds: [1560, 1160] }, ticks)).toEqual(shown);
    // A film without rounds: each change of the score
    expect(board({ ...twice, rounds: [] }, [999, 1000, 1100])).toEqual([[0, 0], [1, 0], [1, 1]]);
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
