import type { SeasonPlayerStatDto } from '@api/models';
import { rankSeasonStats, subLabelOf } from './seasonLeaderboard';

function stat(id: number, gamertag: string, changes: Partial<SeasonPlayerStatDto> = {}): SeasonPlayerStatDto {
  return {
    playerSeasonStatID: id, userID: id + 100, gamertag, teamID: 40, teamName: 'Relentless', stintIndex: 1, isPlayoffs: false,
    isCombined: false, source: 'Matches', gamesPlayed: 10, wins: 6, losses: 4, goals: 5, kills: 50, deaths: 25, assists: 4,
    kdRatio: 2, kdSpread: 25, carrierKills: 6, sprees: 1, multiKills: 2, exterminations: 0, punches: null, roleNote: null, swordKills: null, tradeNote: null, winPercent: 60,
    grabs: null, battingAverage: null, scoringAverage: null, combinedAverage: null, ...changes,
  };
}

describe('rankSeasonStats', () => {
  it('assigns shared competition ranks (1, 1, 3) on ties', () => {
    const rows = [
      stat(1, 'Alpha', { goals: 10 }),
      stat(2, 'Bravo', { goals: 10 }),
      stat(3, 'Charlie', { goals: 7 }),
    ];

    const ranked = rankSeasonStats(rows, 'goals', 'desc');
    expect(ranked.map(r => [r.row.gamertag, r.rank])).toEqual([
      ['Alpha', 1],
      ['Bravo', 1],
      ['Charlie', 3],
    ]);
  });

  it('requires at least 5 games played to rank on rate stats and puts under-5 GP rows at the bottom unranked', () => {
    const rows = [
      stat(1, 'OneGameWonder', { gamesPlayed: 1, goals: 5, kills: 30, deaths: 5, kdRatio: 6.0 }),
      stat(2, 'StarterA', { gamesPlayed: 8, goals: 16, kills: 120, deaths: 60, kdRatio: 2.0 }),
      stat(3, 'StarterB', { gamesPlayed: 5, goals: 15, kills: 90, deaths: 30, kdRatio: 3.0 }),
      stat(4, 'SubThree', { gamesPlayed: 3, goals: 6, kills: 40, deaths: 10, kdRatio: 4.0 }),
    ];

    const byKd = rankSeasonStats(rows, 'kdRatio', 'desc');
    expect(byKd.map(r => [r.row.gamertag, r.rank])).toEqual([
      ['StarterB', 1],
      ['StarterA', 2],
      ['OneGameWonder', null],
      ['SubThree', null],
    ]);

    const byGoalsPerGame = rankSeasonStats(rows, 'goalsPerGame', 'desc');
    expect(byGoalsPerGame.map(r => [r.row.gamertag, r.rank, r.goalsPerGame])).toEqual([
      ['StarterB', 1, 3],
      ['StarterA', 2, 2],
      ['OneGameWonder', null, 5],
      ['SubThree', null, 2],
    ]);
  });

  it('does not apply the 5-game minimum to counting stats like goals', () => {
    const rows = [
      stat(1, 'Sub', { gamesPlayed: 2, goals: 12 }),
      stat(2, 'Starter', { gamesPlayed: 10, goals: 8 }),
    ];

    const ranked = rankSeasonStats(rows, 'goals', 'desc');
    expect(ranked.map(r => [r.row.gamertag, r.rank])).toEqual([
      ['Sub', 1],
      ['Starter', 2],
    ]);
  });

  it('keeps leader ranks when sorting ascending and leaves null values at the bottom', () => {
    const rows = [
      stat(1, 'Top', { punches: 20 }),
      stat(2, 'Low', { punches: 5 }),
      stat(3, 'Missing', { punches: null }),
    ];

    const asc = rankSeasonStats(rows, 'punches', 'asc');
    expect(asc.map(r => [r.row.gamertag, r.rank])).toEqual([
      ['Low', 2],
      ['Top', 1],
      ['Missing', null],
    ]);
  });
});

describe('subLabelOf', () => {
  it('uses roleNote when present, labels unrostered teamID == null as Sub, and leaves rostered rows null', () => {
    expect(subLabelOf(stat(1, 'A', { roleNote: 'Sub' }))).toBe('Sub');
    expect(subLabelOf(stat(2, 'B', { teamID: null, teamName: null, roleNote: null }))).toBe('Sub');
    expect(subLabelOf(stat(3, 'C', { teamID: 40, roleNote: null }))).toBeNull();
  });
});
