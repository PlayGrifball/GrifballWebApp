import { Announcer, heardLines, Line, linesOf } from './replayAnnouncer';
import { readReplay, ReplayFile } from './replayFile';
import { sampleReplayFile } from './replayFile.testing';

describe('replayAnnouncer', () => {
  const said = (lines: readonly Line[]) => lines.map(l => [Math.round(l.tick), l.sound, l.to]);
  /** Ana (0) against Bo (1), both alive all along. */
  const played = (more: Partial<ReplayFile>) => readReplay(sampleReplayFile({
    lives: [0, 1].map(player => ({ player, t: [600, 1200], x: [player * 100, 0], y: [0, 0] })), kills: [], ball: { carries: [], loose: [] }, score: { teams: [], rounds: [] }, ...more,
  }));
  const [one, two] = [{ team: 0 }, { team: 1 }];

  it('says who has the ball, and that it was thrown or dropped, but not as a goal takes it', () => {
    const replay = played({
      ball: { carries: [[0, 100, 200], [0, 700, 800], [1, 900, 1000], [0, 1100, 1200], [1, 1700, 1800]], loose: [] },
      kills: [{ tick: 1001, victim: 1, killer: 0 }], score: { teams: [[1218, 0, 1]], rounds: [] },
    });
    expect(said(linesOf(replay))).toEqual([
      [700, 'sayWeHaveBall', one], [700, 'sayBallTaken', two], [812, 'sayBallThrown', 'all'],
      [900, 'sayBallTaken', one], [900, 'sayWeHaveBall', two], [1001, 'sayCarrierKill', { player: 0 }], [1012, 'sayBallDropped', 'all'],
      [1100, 'sayWeHaveBall', one], [1100, 'sayBallTaken', two], [1200, 'sayGoal', one], [1200, 'sayEnemyScored', two],
      [1700, 'sayBallTaken', one], [1700, 'sayWeHaveBall', two]]);
  });

  it('says that a ball was thrown by how fast it flies a moment after, whoever let go of it', () => {
    // 1.5 feet a tick is 90 a second; a third of that is under the 50 the script asks for
    const flight = (from: number, steps: number) => ({ from, at: [0, 0], path: { t: [from, 60], x: [0, steps], y: [0, 0], z: [0, 0] } });
    const let_go = (steps: number, kills: ReplayFile['kills'] = []) => said(linesOf(played({ ball: { carries: [[0, 700, 800]], loose: [flight(801, steps)] }, kills }))).at(-1);
    expect(let_go(1800)).toEqual([812, 'sayBallThrown', 'all']);
    expect(let_go(600)).toEqual([812, 'sayBallDropped', 'all']);
    // Thrown as they died: it flies all the same
    expect(let_go(1800, [{ tick: 800, victim: 0 }])).toEqual([812, 'sayBallThrown', 'all']);
  });

  it('says a rejection to all when a ball that flew fast was struck out of the air', () => {
    const lines = linesOf(played({ ball: { carries: [], loose: [], strikes: [[900, 1, 61], [700, 0, 50], [800, 0, 38]] } }));
    expect(said(lines)).toEqual([[918, 'sayRejection', 'all']]);
  });

  it('says that the ball was put back when nobody had it in between', () => {
    const loose = [[600, 700], [800, 1000], [1000, 1100], [1300, 1400]].map(([from, to]) => ({ from, to, at: [0, 0] }));
    const lines = linesOf(played({ ball: { carries: [[0, 700, 799]], loose }, score: { teams: [[1200, 1, 1]], rounds: [] } }));
    expect(said(lines).filter(l => l[1] === 'sayBallReset')).toEqual([[1000, 'sayBallReset', 'all']]);
  });

  it('says that a ball is coming after a goal, in a match without rounds that goes on', () => {
    const more = (rounds: number[], loose: number): Partial<ReplayFile> => ({ ball: { carries: [[0, 700, 800]], loose: [{ from: loose, at: [0, 0] }] }, score: { teams: [[926, 0, 1]], rounds } });
    const incoming = (rounds: number[], loose: number) => said(linesOf(played(more(rounds, loose)))).filter(l => l[1] === 'sayBallIncoming');
    expect(incoming([], 1198)).toEqual([[926, 'sayBallIncoming', 'all']]);
    expect(incoming([], 801)).toEqual([]);
    expect(incoming([1400], 1198)).toEqual([]);
  });

  it('says at the start of a round that one team, or either, can win with it', () => {
    const lines = linesOf(played({ score: { teams: [[700, 0, 3], [800, 0, 4], [1000, 1, 4]], rounds: [750, 850, 1050] } }));
    expect(said(lines)).toEqual([[850, 'sayNearing', one], [850, 'sayEnemyNearing', two], [1050, 'sayNextPoint', 'all']]);
  });

  it('says a medal to who earned it and a killed carrier to the killer, and to nobody watched all but the other side\'s', () => {
    const replay = played({ medals: [[900, 1, 1], [800, 1, 0]], ball: { carries: [[0, 700, 800]], loose: [] }, kills: [{ tick: 801, victim: 0, killer: 1 }] });
    const lines = linesOf(replay);
    const heard = (watched: number | null) => heardLines(replay, lines, watched).map(l => l.sound);
    expect(heard(1)).toEqual(['sayBallTaken', 'medal0', 'sayCarrierKill', 'sayBallDropped', 'medal1']);
    expect(heard(0)).toEqual(['sayWeHaveBall', 'sayBallDropped']);
    expect(heard(null)).toEqual(['sayWeHaveBall', 'medal0', 'sayCarrierKill', 'sayBallDropped', 'medal1']);
    // An older decoder's file has no medals
    expect(played({}).medals).toEqual([]);
  });

  it('says one line after another, and none long after its moment but a goal', () => {
    const announcer = new Announcer();
    expect([10, 10.5, 10.6, 14].map(now => announcer.asks('medal0', now, 1.5))).toEqual([10, 11.5, 13, 14.5]);
    expect(announcer.asks('medal0', 14, 1.5)).toEqual(16);
    expect(announcer.asks('medal0', 14, 1.5)).toBeNull();
    expect(announcer.asks('sayGoal', 14, 1.5)).toEqual(17.5);
    expect(announcer.asks('medal0', 19.25, 1)).toBeCloseTo(19.25, 6);
  });
});
