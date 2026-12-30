import type { SeasonPlayerStatDto } from '@api/models';
import {
  filterStatsByPhase,
  formatMetricValue,
  hasBallStats,
  hasGrabStats,
  kdRatioOf,
  kdSpreadOf,
  matchesStatQuery,
  METRICS,
  rankSeasonStats,
  subLabelOf,
  teamStintsByUser,
  winPercentOf,
} from './seasonLeaderboard';

function stat(id: number, gamertag: string, changes: Partial<SeasonPlayerStatDto> = {}): SeasonPlayerStatDto {
  return {
    playerSeasonStatID: id, userID: id + 100, gamertag, teamID: 40, teamName: 'Relentless', stintIndex: 1, isPlayoffs: false,
    isCombined: false, source: 'Matches', gamesPlayed: 10, gamesWithStats: changes.gamesPlayed ?? 10, stopGames: changes.gamesPlayed ?? 10, wins: 6, losses: 4, goals: 5, kills: 50, deaths: 25, assists: 4,
    kdRatio: 2, kdSpread: 25, carrierKills: 6, sprees: 1, multiKills: 2, exterminations: 0, punches: null, roleNote: null, swordKills: null, tradeNote: null, winPercent: 60,
    grabs: null, battingAverage: null, scoringAverage: null, combinedAverage: null,
    allPhasesBattingAverage: null, allPhasesScoringAverage: null, allPhasesCombinedAverage: null,
    playerPhaseBattingAverage: null, playerPhaseScoringAverage: null, playerPhaseCombinedAverage: null,
    playerSeasonBattingAverage: null, playerSeasonScoringAverage: null, playerSeasonCombinedAverage: null, ...changes,
  };
}

describe('rankSeasonStats', () => {
  it('assigns shared competition ranks (1, 1, 3) on ties and breaks ties by goals, kills, then gamertag', () => {
    const rows = [
      stat(1, 'Charlie', { goals: 10, kills: 50 }),
      stat(2, 'Alpha', { goals: 10, kills: 50 }),
      stat(3, 'Bravo', { goals: 10, kills: 60 }),
      stat(4, 'Delta', { goals: 7 }),
    ];

    const ranked = rankSeasonStats(rows, 'goals');
    expect(ranked.map(r => [r.row.gamertag, r.rank])).toEqual([
      ['Bravo', 1],
      ['Alpha', 1],
      ['Charlie', 1],
      ['Delta', 4],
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

  it('divides per-game stats by the games with stats, and stops by the games that record them, as the server does', () => {
    // 10 GP, 2 decided by vote (no box score); only 5 of the others record carrier stops
    const [entry] = rankSeasonStats([stat(1, 'Voter', { gamesPlayed: 10, gamesWithStats: 8, stopGames: 5, goals: 8, kills: 16, assists: 4, carrierKills: 10 })], 'goals');
    expect(formatMetricValue(entry, 'goalsPerGame')).toBe('1.00');
    expect(formatMetricValue(entry, 'killsPerGame')).toBe('2.00');
    expect(formatMetricValue(entry, 'assistsPerGame')).toBe('0.50');
    expect(formatMetricValue(entry, 'stopsPerGame')).toBe('2.00');

    const [none] = rankSeasonStats([stat(2, 'NoStops', { gamesPlayed: 10, gamesWithStats: 10, stopGames: 0, carrierKills: 0 })], 'goals');
    expect(formatMetricValue(none, 'stopsPerGame')).toBe('-');
  });

  it("counts each rate's own games toward the 5-game minimum: games with stats, stop games, and for Win % the games played", () => {
    // 10 GP, but one box score (the rest decided by vote) and one game that records stops
    const rows = [
      stat(1, 'Voted', { gamesPlayed: 10, gamesWithStats: 1, stopGames: 1, goals: 5, carrierKills: 3 }),
      stat(2, 'Steady', { gamesPlayed: 10, goals: 4 }),
    ];
    expect(rankSeasonStats(rows, 'goalsPerGame').map(r => [r.row.gamertag, r.rank])).toEqual([['Steady', 1], ['Voted', null]]);
    expect(rankSeasonStats(rows, 'stopsPerGame').map(r => [r.row.gamertag, r.rank])).toEqual([['Steady', 1], ['Voted', null]]);
    expect(rankSeasonStats([stat(3, 'Few', { gamesPlayed: 10, gamesWithStats: 10, stopGames: 2, carrierKills: 4 }), rows[1]], 'stopsPerGame').map(r => [r.row.gamertag, r.rank])).toEqual([['Steady', 1], ['Few', null]]);
    // Win % is over the games played, votes included
    expect(rankSeasonStats(rows, 'winPercent').map(r => r.rank)).toEqual([1, 1]);
  });

  it('has no carrier stops for a player whose games never recorded them, not a 0', () => {
    const none = stat(1, 'NoStops', { stopGames: 0, carrierKills: 0 });
    const [entry] = rankSeasonStats([none], 'carrierKills');
    expect(entry.rank).toBeNull();
    expect(formatMetricValue(entry, 'carrierKills')).toBe('-');
    expect(rankSeasonStats([none, stat(2, 'Stops', { carrierKills: 0 })], 'carrierKills').map(r => [r.row.gamertag, r.rank])).toEqual([['Stops', 1], ['NoStops', null]]);
  });

  it("lists a player's teams with the notes of each team's own rows", () => {
    const stints = teamStintsByUser([
      stat(1, 'Both', { userID: 7, teamID: 40, teamName: 'Red' }),
      stat(2, 'Both', { userID: 7, teamID: 41, teamName: 'Blue', roleNote: 'Sub', tradeNote: 'From Red' }),
      stat(3, 'Both', { userID: 7, teamID: 41, teamName: 'Blue', isPlayoffs: true, roleNote: 'Sub' }),
      stat(4, 'Free', { userID: 8, teamID: null, teamName: null }),
    ]);
    expect(stints.get(7)).toEqual([
      { teamID: 40, teamName: 'Red', notes: [] },
      { teamID: 41, teamName: 'Blue', notes: ['From Red', 'Sub'] },
    ]);
    expect(stints.get(8)).toEqual([{ teamID: null, teamName: null, notes: ['Sub'] }]);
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

  it('keeps leader ranks when sorting ascending, sorts unqualified non-null rows above nulls, and breaks ties by GP', () => {
    const rows = [
      stat(1, 'Top', { punches: 20, gamesPlayed: 8 }),
      stat(2, 'Low', { punches: 5, gamesPlayed: 6 }),
      stat(3, 'NullLowGp', { punches: null, gamesPlayed: 2 }),
      stat(4, 'NullHighGp', { punches: null, gamesPlayed: 5 }),
    ];

    const asc = rankSeasonStats(rows, 'punches', 'asc');
    expect(asc.map(r => [r.row.gamertag, r.rank])).toEqual([
      ['Low', 2],
      ['Top', 1],
      ['NullHighGp', null],
      ['NullLowGp', null],
    ]);

    const rateAsc = rankSeasonStats([
      stat(1, 'Q1', { gamesPlayed: 6, goals: 12 }),
      stat(2, 'Q2', { gamesPlayed: 5, goals: 15 }),
      stat(3, 'U1', { gamesPlayed: 2, goals: 8 }),
      stat(4, 'U2', { gamesPlayed: 3, goals: 3 }),
    ], 'goalsPerGame', 'asc');
    expect(rateAsc.map(r => [r.row.gamertag, r.rank])).toEqual([
      ['Q1', 2],
      ['Q2', 1],
      ['U2', null],
      ['U1', null],
    ]);
  });

  it('falls back to the default metric when passed an unknown metric key', () => {
    const rows = [stat(1, 'A', { goals: 5 }), stat(2, 'B', { goals: 10 })];
    const ranked = rankSeasonStats(rows, 'unknown' as never);
    expect(ranked.map(r => r.row.gamertag)).toEqual(['B', 'A']);
  });
});

describe('metric helpers and formatting', () => {
  it('computes fallback winPercent, kdRatio, and kdSpread including zero denominators', () => {
    expect(winPercentOf(stat(1, 'A', { winPercent: null, wins: 3, gamesPlayed: 4 }))).toBe(75);
    expect(winPercentOf(stat(2, 'B', { winPercent: null, wins: 0, gamesPlayed: 0 }))).toBeNull();
    expect(kdRatioOf(stat(3, 'C', { kdRatio: null, kills: 15, deaths: 10 }))).toBe(1.5);
    expect(kdRatioOf(stat(4, 'D', { kdRatio: null, kills: 10, deaths: 0 }))).toBeNull();
    expect(kdSpreadOf(stat(5, 'E', { kdSpread: null as unknown as number, kills: 10, deaths: 15 }))).toBe(-5);
  });

  it('formats rate, percentage, ratio, signed spread, nullable, and missing metrics', () => {
    const entry = rankSeasonStats([stat(1, 'A', {
      gamesPlayed: 10, wins: 6, losses: 4, goals: 15, kills: 40, assists: 5, carrierKills: 8,
      deaths: 20, kdRatio: 2, kdSpread: 20, winPercent: 60, punches: 12, swordKills: 3, grabs: 14,
      battingAverage: 55.5, scoringAverage: 70, combinedAverage: 62.5,
    })], 'goals')[0];
    expect(formatMetricValue(entry, 'goalsPerGame')).toBe('1.50');
    expect(formatMetricValue(entry, 'killsPerGame')).toBe('4.00');
    expect(formatMetricValue(entry, 'assistsPerGame')).toBe('0.50');
    expect(formatMetricValue(entry, 'stopsPerGame')).toBe('0.80');
    expect(formatMetricValue(entry, 'winPercent')).toBe('60%');
    expect(formatMetricValue(entry, 'kdRatio')).toBe('2');
    expect(formatMetricValue(entry, 'kdSpread')).toBe('+20');
    expect(formatMetricValue(entry, 'punches')).toBe('12');

    const empty = rankSeasonStats([stat(2, 'B', {
      gamesPlayed: 0, wins: 0, losses: 0, goals: 0, kills: 0, deaths: 0, assists: 0, carrierKills: 0,
      kdRatio: null, kdSpread: -3, winPercent: null, punches: null,
    })], 'goals')[0];
    expect(formatMetricValue(empty, 'goalsPerGame')).toBe('-');
    expect(formatMetricValue(empty, 'killsPerGame')).toBe('-');
    expect(formatMetricValue(empty, 'assistsPerGame')).toBe('-');
    expect(formatMetricValue(empty, 'stopsPerGame')).toBe('-');
    expect(formatMetricValue(empty, 'winPercent')).toBe('-');
    expect(formatMetricValue(empty, 'kdRatio')).toBe('-');
    expect(formatMetricValue(empty, 'kdSpread')).toBe('-3');
    expect(formatMetricValue(empty, 'punches')).toBe('-');
    expect(formatMetricValue(empty, 'unknown' as never)).toBe('-');

    // Exercises every METRICS value() callback
    const sample = entry.row;
    for (const m of METRICS) {
      expect(m.value(sample)).not.toBeNull();
    }
  });

  it('detects ball/grab stats, filters by phase, matches queries, and derives sub labels', () => {
    const reg = stat(1, 'Alpha', { isPlayoffs: false, teamName: 'Relentless', punches: 4 });
    const po = stat(2, 'Bravo', { isPlayoffs: true, teamID: null, teamName: null, grabs: 10 });
    expect(hasBallStats([reg])).toBeTrue();
    expect(hasBallStats([stat(9, 'SwordOnly', { punches: null, swordKills: 3 })])).toBeTrue();
    expect(hasBallStats([po])).toBeFalse();
    expect(hasGrabStats([po])).toBeTrue();
    expect(hasGrabStats([stat(10, 'BatOnly', { grabs: null, battingAverage: 55 })])).toBeTrue();
    expect(hasGrabStats([stat(11, 'ScoreOnly', { grabs: null, scoringAverage: 70 })])).toBeTrue();
    expect(hasGrabStats([stat(12, 'CombOnly', { grabs: null, combinedAverage: 60 })])).toBeTrue();
    expect(hasGrabStats([reg])).toBeFalse();
    expect(filterStatsByPhase([reg, po], [reg], 'all')).toEqual([reg]);
    expect(filterStatsByPhase([reg, po], [reg], 'regular')).toEqual([reg]);
    expect(filterStatsByPhase([reg, po], [reg], 'playoffs')).toEqual([po]);
    expect(matchesStatQuery(reg, '')).toBeTrue();
    expect(matchesStatQuery(reg, 'relent')).toBeTrue();
    expect(matchesStatQuery(po, 'relent')).toBeFalse();

    expect(subLabelOf(stat(1, 'A', { roleNote: 'Sub' }))).toBe('Sub');
    expect(subLabelOf(stat(2, 'B', { teamID: null, teamName: null, roleNote: null }))).toBe('Sub');
    expect(subLabelOf(stat(3, 'C', { teamID: 40, roleNote: null }))).toBeNull();
  });

  it('breaks ties by goals, handles identical rows, and orders unqualified null vs non-null rate rows', () => {
    const byWins = rankSeasonStats([
      stat(1, 'LowGoals', { wins: 5, goals: 4, kills: 80 }),
      stat(2, 'HighGoals', { wins: 5, goals: 12, kills: 20 }),
      stat(3, 'Twin', { wins: 3, goals: 2, kills: 10 }),
      stat(4, 'Twin', { wins: 3, goals: 2, kills: 10 }),
    ], 'wins');
    expect(byWins.map(r => r.row.gamertag)).toEqual(['HighGoals', 'LowGoals', 'Twin', 'Twin']);

    const nullRateFirst = rankSeasonStats([
      stat(1, 'NullKd', { gamesPlayed: 2, deaths: 0, kdRatio: null, goals: 10 }),
      stat(2, 'HasKdB', { gamesPlayed: 2, deaths: 10, kills: 10, kdRatio: 1.0, goals: 4 }),
      stat(3, 'HasKdA', { gamesPlayed: 2, deaths: 10, kills: 10, kdRatio: 1.0, goals: 8 }),
      stat(4, 'HasKdLowGp', { gamesPlayed: 1, deaths: 5, kills: 5, kdRatio: 1.0, goals: 9 }),
    ], 'kdRatio');
    expect(nullRateFirst.map(r => r.row.gamertag)).toEqual(['HasKdA', 'HasKdB', 'HasKdLowGp', 'NullKd']);

    const nonNullFirst = rankSeasonStats([
      stat(2, 'HasKdB', { gamesPlayed: 2, deaths: 10, kills: 10, kdRatio: 1.0, goals: 4 }),
      stat(1, 'NullKd', { gamesPlayed: 2, deaths: 0, kdRatio: null, goals: 10 }),
    ], 'kdRatio');
    expect(nonNullFirst.map(r => r.row.gamertag)).toEqual(['HasKdB', 'NullKd']);
  });
});
