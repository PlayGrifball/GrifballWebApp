import type { PlayerSeasonStatDetailDto } from '@api/models';
import { DEFAULT_HUD_COLORS } from '@shared/charts/hudColors';
import { seasonInfo } from '@shared/testing/seasonInfo.stub';
import { activityOption, activityYears, careerArcOption, careerSeasons, CareerRates, mmrHistoryOption, playStyle, playStyleOption, signed } from './profileCharts';

/** A player's line for specs: 10 games of season `seasonID`, 6-4, 20 kills, 10 deaths, 5 goals, unless changed. */
function line(seasonID: number, changes: Partial<PlayerSeasonStatDetailDto> = {}, start = `2025-0${seasonID}-01T00:00:00Z`): PlayerSeasonStatDetailDto {
  return {
    season: seasonInfo(seasonID, { start }), userID: 1, gamertag: 'Grif', gamesPlayed: 10, gamesWithStats: 10, stopGames: 10, wins: 6, losses: 4, kills: 20, deaths: 10,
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
      // Two that started together: by ID
      expect(careerSeasons([line(5, {}, '2025-01-01T00:00:00Z'), line(4, {}, '2025-01-01T00:00:00Z')]).map(s => s.seasonID)).toEqual([4, 5]);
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

  describe('playStyle', () => {
    const career = (changes: Partial<CareerRates> = {}): CareerRates =>
      ({ gamesPlayed: 10, gamesDecidedByVote: 0, wins: 5, losses: 5, kills: 100, assists: 20, punches: null, goalsPerGame: 1, stopsPerGame: 3, ...changes });

    it('scores each rate against the league\'s, 50 its average and 100 twice it or more, leaving out what isn\'t kept', () => {
      const spokes = playStyle(career({ kills: 200, goalsPerGame: 0.5, wins: 8, losses: 2 }), career({ gamesPlayed: 100, kills: 1000, assists: 200 }));
      expect(spokes.map(s => [s.name, s.score])).toEqual([
        ['Kills / G', 100], ['Goals / G', 25], ['Carrier stops / G', 50], ['Assists / G', 50], ['Win %', 80],
      ]);
      expect(spokes[0]).toEqual(jasmine.objectContaining({ player: 20, league: 10 }));
    });

    it('counts kills, assists and punches over games with a box score, as the server counts goals and stops a game', () => {
      // Half the player's games were decided by vote: no box score, so their 100 kills came in 5 games
      const spokes = playStyle(career({ gamesDecidedByVote: 5, punches: 10 }), career({ punches: 10 }));
      expect(spokes.find(s => s.name === 'Kills / G')!.player).toBe(20);
      expect(spokes.find(s => s.name === 'Punches / G')).toEqual(jasmine.objectContaining({ player: 2, league: 1 }));
      expect(spokes.find(s => s.name === 'Goals / G')!.player).toBe(1);
    });

    it('leaves out a rate the league has none of, and a player without games has no rates', () => {
      expect(playStyle(career(), career({ goalsPerGame: 0 })).map(s => s.name)).not.toContain('Goals / G');
      expect(playStyle(career({ stopsPerGame: null }), career()).map(s => s.name)).not.toContain('Carrier stops / G');
      expect(playStyle(career({ gamesPlayed: 0, wins: 0, losses: 0, goalsPerGame: null, stopsPerGame: null }), career())).toEqual([]);
    });
  });

  it('draws the play style as the player\'s shape over the league\'s average, every rate in the tooltip', () => {
    const option = playStyleOption([{ name: 'Kills / G', player: 2, league: 1, score: 100 }], 'Grif')(DEFAULT_HUD_COLORS);
    const data = (option.series as { data: { name: string; value: number[] }[] }[])[0].data;
    expect(data.map(d => [d.name, d.value])).toEqual([['Grif', [100]], ['League average', [50]]]);
    expect((option.tooltip as { formatter: () => string }).formatter()).toBe('Kills / G: <b>2</b> (league 1)');
  });

  it('signs a change', () => {
    expect([signed(25), signed(-10), signed(0)]).toEqual(['+25', '-10', '0']);
  });

  describe('mmrHistoryOption', () => {
    const points = [
      { at: '2026-10-01T01:00:00Z', mmr: 1025, change: 25, kind: 'Game' as const },
      { at: '2026-10-02T01:00:00Z', mmr: 1055, change: 30, kind: 'Adjustment' as const },
    ];
    const option = mmrHistoryOption(1000, points)(DEFAULT_HUD_COLORS);
    const series = (option.series as { data: number[][]; markPoint: { data: { value: string }[] } }[])[0];

    it('steps from where the MMR started through each change, pinning staff adjustments', () => {
      expect(series.data.map(d => d[1])).toEqual([1000, 1025, 1055]);
      expect(series.data[0][0]).toBe(Date.parse(points[0].at) - 1);
      expect(series.markPoint.data.map(d => d.value)).toEqual(['+30']);
    });

    it('says the MMR and its change in the tooltip, an adjustment as staff\'s', () => {
      const tooltip = (option.tooltip as { formatter: (p: unknown) => string }).formatter;
      // The date as the visitor's clock has it
      const day = new Date(points[1].at).toLocaleDateString('en-US', { month: 'short', day: 'numeric', year: 'numeric' });
      expect(tooltip([{ value: [Date.parse(points[1].at), 1055] }])).toBe(`${day}<br>MMR <b>1055</b> (+30, staff adjustment)`);
      expect(tooltip([{ value: [Date.parse(points[0].at) - 1, 1000] }])).toContain('MMR <b>1000</b>');
      expect(mmrHistoryOption(1000, [])(DEFAULT_HUD_COLORS).series).toEqual([jasmine.objectContaining({ data: [] })]);
    });
  });

  it('pins every change no game made, and names it in the tooltip', () => {
    const points = [
      { at: '2026-10-01T01:00:00Z', mmr: 980, change: -20, kind: 'LowPriority' as const },
      { at: '2026-10-02T01:00:00Z', mmr: 1000, change: 20, kind: 'Merge' as const },
    ];
    const option = mmrHistoryOption(1000, points)(DEFAULT_HUD_COLORS);
    const series = (option.series as { markPoint: { data: { name: string; value: string }[] } }[])[0];
    expect(series.markPoint.data.map(d => [d.name, d.value])).toEqual([['Low priority', '-20'], ['Merge', '+20']]);
    const tooltip = (option.tooltip as { formatter: (p: unknown) => string }).formatter;
    expect(tooltip([{ value: [Date.parse(points[0].at), 980] }])).toContain('(-20, low-priority forfeit)');
    expect(tooltip([{ value: [Date.parse(points[1].at), 1000] }])).toContain('(+20, accounts merged)');
  });

  describe('activity', () => {
    const days = [{ date: '2025-12-30', games: 2 }, { date: '2026-01-02', games: 5 }, { date: '2026-03-01', games: 1 }];

    it('gives the years played, latest first', () => {
      expect(activityYears(days)).toEqual([2026, 2025]);
    });

    it('draws the year asked for as a calendar, colored up to its busiest night', () => {
      const option = activityOption(days, 2026)(DEFAULT_HUD_COLORS);
      expect((option.series as { data: unknown[] }[])[0].data).toEqual([['2026-01-02', 5], ['2026-03-01', 1]]);
      expect((option.visualMap as { max: number }).max).toBe(5);
      expect((option.calendar as { range: string }).range).toBe('2026');
      const tooltip = (option.tooltip as { formatter: (p: unknown) => string }).formatter;
      expect(tooltip({ value: ['2026-03-01', 1] })).toBe('2026-03-01: <b>1</b> game');
      expect(tooltip({ value: ['2026-01-02', 5] })).toBe('2026-01-02: <b>5</b> games');
    });
  });
});
