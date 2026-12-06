import type { PlayerSeasonStatDetailDto } from '@api/models';
import { DEFAULT_HUD_COLORS } from '@shared/charts/hudColors';
import { seasonInfo } from '@shared/testing/seasonInfo.stub';
import { careerArcOption, careerSeasons } from './profileCharts';

/** A player's line for specs: 10 games of season `seasonID`, 6-4, 20 kills, 10 deaths, 5 goals, unless changed. */
function line(seasonID: number, changes: Partial<PlayerSeasonStatDetailDto> = {}, start = `2025-0${seasonID}-01T00:00:00Z`): PlayerSeasonStatDetailDto {
  return {
    season: seasonInfo(seasonID, { start }), userID: 1, gamertag: 'Grif', gamesPlayed: 10, wins: 6, losses: 4, kills: 20, deaths: 10,
    assists: 0, goals: 5, carrierKills: 0, exterminations: 0, multiKills: 0, sprees: 0, isCombined: false, isPlayoffs: false,
    stintIndex: 1, source: 'App', teamID: 1, teamName: 'Team', tradeNote: null, roleNote: null, kdRatio: 2, kdSpread: 10,
    winPercent: 60, score: null, punches: null, grabs: null, swordKills: null, damageDealt: null, damageTaken: null,
    gameVersionID: 6, gameVersionName: 'Halo Infinite', gameVersionSlug: 'infinite', playerSeasonStatID: null,
    battingAverage: null, scoringAverage: null, combinedAverage: null, allPhasesBattingAverage: null, allPhasesScoringAverage: null,
    allPhasesCombinedAverage: null, playerPhaseBattingAverage: null, playerPhaseScoringAverage: null, playerPhaseCombinedAverage: null,
    playerSeasonBattingAverage: null, playerSeasonScoringAverage: null, playerSeasonCombinedAverage: null,
    ...changes,
  };
}

describe('profileCharts', () => {
  describe('careerSeasons', () => {
    it('adds up a season\'s lines (regular season, playoffs, stints) before working out its rates', () => {
      const seasons = careerSeasons([
        line(1),
        line(1, { isPlayoffs: true, gamesPlayed: 10, wins: 2, losses: 8, kills: 10, deaths: 20, goals: 15 }),
      ]);
      expect(seasons).toEqual([{ seasonID: 1, name: 'Season 1', start: '2025-01-01T00:00:00Z', kd: 1, goalsPerGame: 1, winPercent: 40, gamesPlayed: 20 }]);
    });

    it('puts the seasons in the order they started, whatever order the lines come in', () => {
      const seasons = careerSeasons([line(3), line(1), line(2)]);
      expect(seasons.map(s => s.seasonID)).toEqual([1, 2, 3]);
    });

    it('leaves out a season with no games, and gives no K/D or win rate where there is nothing to divide by', () => {
      const seasons = careerSeasons([line(1, { gamesPlayed: 0 }), line(2, { deaths: 0, wins: 0, losses: 0 })]);
      expect(seasons.map(s => s.seasonID)).toEqual([2]);
      expect(seasons[0].kd).toBeNull();
      expect(seasons[0].winPercent).toBeNull();
    });
  });

  describe('careerArcOption', () => {
    it('draws K/D and goals a game as lines and win percentage as bars on its own axis, a point per season', () => {
      const option = careerArcOption(careerSeasons([line(1), line(2, { kills: 30 })]))(DEFAULT_HUD_COLORS);
      const series = option.series as { name: string; type: string; data: unknown[]; yAxisIndex?: number }[];
      expect(series.map(s => [s.name, s.type])).toEqual([['K/D', 'line'], ['Goals per game', 'line'], ['Win %', 'bar']]);
      expect(series[0].data).toEqual([2, 3]);
      expect(series[2].yAxisIndex).toBe(1);
      expect((option.xAxis as { data: string[] }).data).toEqual(['Season 1', 'Season 2']);
    });

    it('scrolls a long career, showing its last sixteen seasons first', () => {
      const lines = Array.from({ length: 20 }, (_, i) => line(i + 1, {}, `20${10 + i}-01-01T00:00:00Z`));
      const option = careerArcOption(careerSeasons(lines))(DEFAULT_HUD_COLORS);
      expect(option.dataZoom).toEqual([{ type: 'inside', startValue: 4 }]);
      expect(careerArcOption(careerSeasons(lines.slice(0, 3)))(DEFAULT_HUD_COLORS).dataZoom).toEqual([]);
    });
  });
});
