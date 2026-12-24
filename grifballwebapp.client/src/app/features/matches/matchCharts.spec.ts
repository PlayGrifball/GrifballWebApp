import type { SeasonMatchGameParticipantDto } from '@api/models';
import { DEFAULT_HUD_COLORS } from '@shared/charts/hudColors';
import { describeSides, flowGames, headToHeadOption, matchSideStats, seriesFlowOption, seriesSideStats } from './matchCharts';

const colors = DEFAULT_HUD_COLORS;

function participant(changes: Partial<SeasonMatchGameParticipantDto> = {}): SeasonMatchGameParticipantDto {
  return { gamertag: 'Grif', userID: 1, kills: 10, deaths: 5, assists: 2, bombScores: 1, kdRatio: 2, score: null, ...changes };
}

type Series = { name: string; data: number[]; label: { formatter: (p: { value: unknown }) => string } };

describe('matchCharts', () => {
  describe('flowGames', () => {
    it('gives the games with both scores, in game order', () => {
      const games = flowGames([
        { matchNumber: 2, homeScore: 1, awayScore: 3 },
        { matchNumber: 3, homeScore: null, awayScore: 2 },
        { matchNumber: 1, homeScore: 3, awayScore: 0 },
      ]);
      expect(games).toEqual([{ label: 'Game 1', home: 3, away: 0 }, { label: 'Game 2', home: 1, away: 3 }]);
    });
  });

  describe('seriesFlowOption', () => {
    it('draws home to the left in red and away to the right in blue, games top down, labels without a zero score', () => {
      const option = seriesFlowOption([{ label: 'Game 1', home: 3, away: 0 }], 'Reds', 'Blues')(colors);
      const [home, away] = option.series as Series[];
      expect([home.name, away.name]).toEqual(['Reds', 'Blues']);
      expect(home.data).toEqual([-3]);
      expect(away.data).toEqual([0]);
      expect(home.label.formatter({ value: -3 })).toBe('3');
      expect(away.label.formatter({ value: 0 })).toBe('');
      expect((option.yAxis as { inverse: boolean }).inverse).toBeTrue();
      const xAxis = option.xAxis as { min: number; max: number; axisLabel: { formatter: (v: number) => string } };
      // A fifth more than the longest bar: room for its number past its end
      expect([xAxis.min, xAxis.max]).toEqual([-4, 4]);
      expect([(home as unknown as { label: { position: string } }).label.position, (away as unknown as { label: { position: string } }).label.position]).toEqual(['left', 'right']);
      expect(xAxis.axisLabel.formatter(-2)).toBe('2');
      expect(xAxis.axisLabel).toEqual(jasmine.objectContaining({ showMinLabel: false, showMaxLabel: false }));
    });
  });

  describe('headToHeadOption', () => {
    it('labels a zero stat, which is worth showing in a head to head, and shows tooltip values unsigned', () => {
      const option = headToHeadOption([{ label: 'Goals', home: 0, away: 2 }], 'Reds', 'Blues')(colors);
      const [home] = option.series as Series[];
      expect(home.label.formatter({ value: -0 })).toBe('0');
      expect((option.tooltip as { valueFormatter: (v: unknown) => string }).valueFormatter(-4)).toBe('4');
    });
  });

  it('draws a game\'s own teams in the game\'s colors, and a series\' sides in the site\'s', () => {
    const hues = (teams: boolean) => (headToHeadOption([{ label: 'Goals', home: 1, away: 2 }], 'Eagle', 'Cobra', teams)(colors).series as { itemStyle: { color: string } }[]).map(side => side.itemStyle.color);
    expect(hues(true)).toEqual([colors.blue, colors.red]);
    expect(hues(false)).toEqual([colors.red, colors.blue]);
  });

  describe('seriesSideStats', () => {
    it('adds up each side\'s goals, kills, deaths and assists', () => {
      const stats = seriesSideStats([participant(), participant({ kills: 4 })], [participant({ bombScores: 3, deaths: 9 })]);
      expect(stats).toEqual([
        { label: 'Goals', home: 2, away: 3 },
        { label: 'Kills', home: 14, away: 10 },
        { label: 'Deaths', home: 10, away: 9 },
        { label: 'Assists', home: 4, away: 2 },
      ]);
    });
  });

  describe('matchSideStats', () => {
    it('adds up each team\'s match stats, damage in hundreds and medals by count', () => {
      const player = { goals: null, kills: 3, deaths: 2, assists: 1, damageDealt: 1250, meleeKills: 2, medals: [{ count: 2 }, { count: 1 }] };
      const stats = matchSideStats([player, { ...player, goals: 2 }], [{ ...player, damageDealt: 40 }]);
      expect(stats).toEqual([
        { label: 'Goals', home: 2, away: 0 },
        { label: 'Kills', home: 6, away: 3 },
        { label: 'Deaths', home: 4, away: 2 },
        { label: 'Assists', home: 2, away: 1 },
        { label: 'Damage /100', home: 25, away: 0 },
        { label: 'Melee kills', home: 4, away: 2 },
        { label: 'Medals', home: 6, away: 3 },
      ]);
    });
  });

  it('describes both sides\' values in words', () => {
    expect(describeSides('Series flow', [{ label: 'Game 1', home: 3, away: 1 }], 'Reds', 'Blues'))
      .toBe('Series flow, Reds against Blues: Game 1 3 to 1');
  });
});
