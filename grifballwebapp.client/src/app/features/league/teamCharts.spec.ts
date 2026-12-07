import type { TeamHistorySeasonDto } from '@api/models';
import { DEFAULT_HUD_COLORS } from '@shared/charts/hudColors';
import { seasonInfo } from '@shared/testing/seasonInfo.stub';
import { stat } from './season/seasonCharts/seasonStat.stub';
import { franchiseOption, franchiseSeasons, rosterShareOption, rosterShares } from './teamCharts';

const colors = DEFAULT_HUD_COLORS;

function historySeason(seasonID: number, start: string, changes: Partial<TeamHistorySeasonDto> = {}): TeamHistorySeasonDto {
  return {
    season: seasonInfo(seasonID, { start }), teamID: seasonID * 10, teamName: 'Reds', wins: 6, losses: 2, recordFromSource: false,
    titles: [], players: [], ...changes,
  };
}

describe('teamCharts', () => {
  describe('franchiseSeasons', () => {
    it('puts the seasons oldest first with each one\'s win percentage', () => {
      const seasons = franchiseSeasons([
        historySeason(2, '2025-06-01T00:00:00Z', { wins: 1, losses: 2, titles: ['Pro'] }),
        historySeason(1, '2025-01-01T00:00:00Z', { wins: 0, losses: 0 }),
      ]);
      expect(seasons).toEqual([
        { name: 'Season 1', wins: 0, losses: 0, winPercent: null, titles: [] },
        { name: 'Season 2', wins: 1, losses: 2, winPercent: 33.3, titles: ['Pro'] },
      ]);
    });
  });

  describe('franchiseOption', () => {
    const seasons = franchiseSeasons([
      historySeason(1, '2025-01-01T00:00:00Z'),
      historySeason(2, '2025-06-01T00:00:00Z', { wins: 9, losses: 1, titles: ['Pro <A>'] }),
    ]);
    const option = franchiseOption(seasons)(colors);
    type Series = { name: string; data: unknown[]; markPoint?: { data: { coord: unknown[] }[] } };

    it('stacks wins on losses with the win percentage on its own axis, starring the title seasons', () => {
      const series = option.series as Series[];
      expect(series.map(s => s.name)).toEqual(['Wins', 'Losses', 'Win %']);
      expect(series[0].data).toEqual([6, 9]);
      expect(series[2].markPoint!.data.map(d => d.coord)).toEqual([[1, 90]]);
    });

    it('says a season\'s record and titles in its tooltip, names escaped', () => {
      const tooltip = (option.tooltip as { formatter: (p: unknown) => string }).formatter([{ dataIndex: 1 }]);
      expect(tooltip).toBe('<b>Season 2</b><br>9-1 (90%)<br>★ Pro &lt;A&gt;');
      expect((option.tooltip as { formatter: (p: unknown) => string }).formatter([{ dataIndex: 0 }])).toBe('<b>Season 1</b><br>6-2 (75%)');
    });
  });

  describe('rosterShares', () => {
    it('adds up each player\'s lines and leaves out those with none, most first', () => {
      const shares = rosterShares([
        stat(1, 'Grif', { goals: 2 }),
        stat(1, 'Grif', { goals: 3, isPlayoffs: true }),
        stat(2, 'Simmons', { goals: 7 }),
        stat(3, 'Donut', { goals: 0 }),
      ], 'goals');
      expect(shares).toEqual([{ userID: 102, name: 'Simmons', value: 7 }, { userID: 101, name: 'Grif', value: 5 }]);
    });
  });

  describe('rosterShareOption', () => {
    it('draws a slice a player and says the share in the tooltip', () => {
      const option = rosterShareOption([{ name: '<b>', value: 3 }], 'goals')(colors);
      expect((option.series as { data: unknown[] }[])[0].data).toEqual([{ name: '<b>', value: 3 }]);
      expect((option.tooltip as { formatter: (p: unknown) => string }).formatter({ name: '<b>', value: 3, percent: 100 })).toBe('&lt;b&gt;: 3 goals (100%)');
    });
  });

  it('stars a title season without games at the top, and says no win percentage for it', () => {
    const seasons = franchiseSeasons([historySeason(1, '2025-01-01T00:00:00Z', { wins: 0, losses: 0, titles: ['Pro'] }), historySeason(2, '2025-06-01T00:00:00Z')]);
    const option = franchiseOption(seasons)(colors);
    expect((option.series as { markPoint?: { data: { coord: unknown[] }[] } }[])[2].markPoint!.data[0].coord).toEqual([0, 100]);
    expect((option.tooltip as { formatter: (p: unknown) => string }).formatter([{ dataIndex: 0 }])).toBe('<b>Season 1</b><br>0-0<br>★ Pro');
  });

  it('puts players with the same share in name order', () => {
    expect(rosterShares([stat(1, 'Zed', { goals: 2 }), stat(2, 'Amy', { goals: 2 })], 'goals').map(s => s.name)).toEqual(['Amy', 'Zed']);
  });
});
