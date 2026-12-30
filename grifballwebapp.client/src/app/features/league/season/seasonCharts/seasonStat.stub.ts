import type { SeasonPlayerStatDto } from '@api/models';

/** A player's season line for specs: 10 games for Relentless, 6-4, 5 goals, 50 kills, 25 deaths, 6 stops, unless changed. */
export function stat(id: number, gamertag: string, changes: Partial<SeasonPlayerStatDto> = {}): SeasonPlayerStatDto {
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
