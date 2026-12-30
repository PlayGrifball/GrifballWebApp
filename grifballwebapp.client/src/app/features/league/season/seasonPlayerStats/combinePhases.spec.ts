import type { SeasonPlayerStatDto } from '@api/models';
import { combineByUser, combinePhases } from './combinePhases';

function stat(changes: Partial<SeasonPlayerStatDto> = {}): SeasonPlayerStatDto {
  return {
    playerSeasonStatID: 1, userID: 101, gamertag: 'Alpha', teamID: 40, teamName: 'Relentless', stintIndex: 1, isPlayoffs: false,
    isCombined: false, source: 'Matches', gamesPlayed: 10, gamesWithStats: changes.gamesPlayed ?? 10, stopGames: changes.gamesPlayed ?? 10, wins: 7, losses: 3, goals: 5, kills: 50, deaths: 25, assists: 4,
    kdRatio: 2, kdSpread: 25, carrierKills: 6, sprees: 1, multiKills: 2, exterminations: 0, punches: null, roleNote: null, swordKills: null, tradeNote: null, winPercent: 70,
    grabs: null, battingAverage: null, scoringAverage: null, combinedAverage: null,
    allPhasesBattingAverage: null, allPhasesScoringAverage: null, allPhasesCombinedAverage: null,
    playerPhaseBattingAverage: null, playerPhaseScoringAverage: null, playerPhaseCombinedAverage: null,
    playerSeasonBattingAverage: null, playerSeasonScoringAverage: null, playerSeasonCombinedAverage: null, ...changes,
  };
}

describe('combinePhases', () => {
  it("adds a player's regular season and playoffs together, recounting the ratios", () => {
    const [line, ...rest] = combinePhases([
      stat({ punches: 4 }),
      stat({ isPlayoffs: true, gamesPlayed: 2, wins: 1, losses: 1, goals: 1, kills: 8, deaths: 9, assists: 1, carrierKills: 2, punches: null, tradeNote: 'From Blue' }),
    ]);
    expect(rest).toEqual([]);
    expect(line).toEqual(jasmine.objectContaining({
      userID: 101, teamID: 40, gamesPlayed: 12, wins: 8, losses: 4, winPercent: 66.7, goals: 6, kills: 58, deaths: 34,
      kdRatio: 1.71, kdSpread: 24, assists: 5, carrierKills: 8, punches: 4, swordKills: null, tradeNote: 'From Blue',
      playerSeasonStatID: null,
    }));
  });

  it('adds up the games with stats and the games that record stops', () => {
    const [line] = combinePhases([
      stat({ gamesPlayed: 10, gamesWithStats: 8, stopGames: 8 }),
      stat({ isPlayoffs: true, gamesPlayed: 2, gamesWithStats: 2, stopGames: 0 }),
    ]);
    expect(line).toEqual(jasmine.objectContaining({ gamesPlayed: 12, gamesWithStats: 10, stopGames: 8 }));
  });

  it("gives a combined line the server's averages over both phases, and keeps a single row as it is", () => {
    const single = stat({ userID: 102, gamertag: 'Bravo', battingAverage: 60, scoringAverage: 70, combinedAverage: 65, grabs: 10 });
    const together = { allPhasesBattingAverage: 54, allPhasesScoringAverage: 60, allPhasesCombinedAverage: 57 };
    const lines = combinePhases([
      single,
      stat({ battingAverage: 67, scoringAverage: 50, combinedAverage: 59, grabs: 10, ...together }),
      stat({ isPlayoffs: true, battingAverage: 25, scoringAverage: 80, combinedAverage: 53, grabs: 5, ...together }),
    ]);
    expect(lines.find(l => l.userID === 102)).toBe(single);
    expect(lines.find(l => l.userID === 101)).toEqual(jasmine.objectContaining({ grabs: 15, battingAverage: 54, scoringAverage: 60, combinedAverage: 57 }));
  });

  it("leaves a combined line's averages empty when the server can't count them", () => {
    const [line] = combinePhases([
      stat({ battingAverage: 60, grabs: 10 }),
      stat({ isPlayoffs: true, battingAverage: 50, grabs: 3 }),
    ]);
    expect(line).toEqual(jasmine.objectContaining({ grabs: 13, battingAverage: null, scoringAverage: null, combinedAverage: null }));
  });

  it('keeps the role note, and leaves the ratios empty when no game or death is recorded', () => {
    const [line] = combinePhases([
      stat({ gamesPlayed: 0, wins: 0, losses: 0, kills: 0, deaths: 0, roleNote: 'Sub' }),
      stat({ isPlayoffs: true, gamesPlayed: 0, wins: 0, losses: 0, kills: 0, deaths: 0 }),
    ]);
    expect(line).toEqual(jasmine.objectContaining({ roleNote: 'Sub', tradeNote: null, winPercent: null, kdRatio: null, kdSpread: 0 }));
  });

  it('orders equal goals by kills, then gamertag', () => {
    const lines = combinePhases([
      stat({ userID: 1, gamertag: 'Zed', goals: 2, kills: 5 }),
      stat({ userID: 2, gamertag: 'Amy', goals: 2, kills: 5 }),
      stat({ userID: 3, gamertag: 'Max', goals: 2, kills: 9 }),
    ]);
    expect(lines.map(l => l.gamertag)).toEqual(['Max', 'Amy', 'Zed']);
  });

  it("rounds halves to even, as the server's decimal does", () => {
    const [line] = combinePhases([
      stat({ gamesPlayed: 8, wins: 3, losses: 5, kills: 4, deaths: 4 }),
      stat({ isPlayoffs: true, gamesPlayed: 8, wins: 2, losses: 6, kills: 5, deaths: 4 }),
    ]);
    // 9 / 8 = 1.125 -> 1.12; 5 / 16 = 31.25 % -> 31.2
    expect(line).toEqual(jasmine.objectContaining({ kdRatio: 1.12, winPercent: 31.2 }));
    // 3 / 8 = 0.375 -> 0.38 (the odd half goes up)
    const [odd] = combinePhases([stat({ kills: 1, deaths: 4 }), stat({ isPlayoffs: true, kills: 2, deaths: 4 })]);
    expect(odd).toEqual(jasmine.objectContaining({ kdRatio: 0.38 }));
  });

  it('orders gamertags by code point, not by locale', () => {
    const lines = combinePhases([stat({ userID: 1, gamertag: 'amy' }), stat({ userID: 2, gamertag: 'Zed' })]);
    expect(lines.map(l => l.gamertag)).toEqual(['Zed', 'amy']);
  });

  it('keeps one player on two teams with equal stats in the order given', () => {
    const lines = combinePhases([stat({ teamID: 40, teamName: 'A' }), stat({ teamID: 41, teamName: 'B' })]);
    expect(lines.map(l => l.teamID)).toEqual([40, 41]);
  });

  it('keeps a traded player apart by team, most goals first', () => {
    const lines = combinePhases([
      stat({ teamID: 40, goals: 2 }),
      stat({ teamID: 41, teamName: 'Blue', stintIndex: 2, goals: 3 }),
      stat({ teamID: 41, teamName: 'Blue', isPlayoffs: true, goals: 4 }),
    ]);
    expect(lines.map(l => [l.teamID, l.goals])).toEqual([[41, 7], [40, 2]]);
  });
});

describe('combineByUser', () => {
  it("merges a traded or subbed player across teams in a phase, preferring a rostered team, with the server's averages over that phase", () => {
    const inPhase = { playerPhaseBattingAverage: 50, playerPhaseScoringAverage: 60, playerPhaseCombinedAverage: 55 };
    const lines = combineByUser([
      stat({ userID: 1, teamID: null, teamName: null, goals: 4, kills: 10, deaths: 5, gamesPlayed: 2, roleNote: 'Sub', ...inPhase }),
      stat({ userID: 1, teamID: 41, teamName: 'Blue', stintIndex: 2, goals: 6, kills: 20, deaths: 15, gamesPlayed: 3, allPhasesBattingAverage: 60, ...inPhase }),
      stat({ userID: 2, gamertag: 'Bravo', teamID: 42, teamName: 'Green', goals: 15, kills: 30, deaths: 10, gamesPlayed: 5 }),
    ]);
    expect(lines.map(l => [l.userID, l.goals, l.gamesPlayed])).toEqual([[2, 15, 5], [1, 10, 5]]);
    expect(lines[1]).toEqual(jasmine.objectContaining({
      teamID: 41,
      teamName: 'Blue',
      kdRatio: 1.5,
      roleNote: 'Sub',
      battingAverage: 50,
      scoringAverage: 60,
      combinedAverage: 55,
    }));
  });

  it("gives a player of both phases the server's averages over the whole season, across teams or on one", () => {
    const season = { playerSeasonBattingAverage: 58, playerSeasonScoringAverage: 55, playerSeasonCombinedAverage: 57 };
    const [traded, stayed] = combineByUser([
      stat({ userID: 1, teamID: 40, goals: 9, grabs: 10, allPhasesBattingAverage: 60, ...season }),
      stat({ userID: 1, teamID: 41, isPlayoffs: true, goals: 9, grabs: 5, allPhasesBattingAverage: 80, ...season }),
      stat({ userID: 2, gamertag: 'Bravo', teamID: 40, goals: 1, grabs: 10, playerSeasonBattingAverage: 54, playerSeasonScoringAverage: 60, playerSeasonCombinedAverage: 57 }),
      stat({ userID: 2, gamertag: 'Bravo', teamID: 40, isPlayoffs: true, goals: 1, grabs: 5, playerSeasonBattingAverage: 54, playerSeasonScoringAverage: 60, playerSeasonCombinedAverage: 57 }),
    ]);
    expect(traded).toEqual(jasmine.objectContaining({ userID: 1, grabs: 15, battingAverage: 58, scoringAverage: 55, combinedAverage: 57 }));
    expect(stayed).toEqual(jasmine.objectContaining({ userID: 2, grabs: 15, battingAverage: 54, scoringAverage: 60, combinedAverage: 57 }));
  });
});
