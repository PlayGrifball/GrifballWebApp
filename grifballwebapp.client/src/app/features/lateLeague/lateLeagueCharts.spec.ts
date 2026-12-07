import type { MatchmakingLadderRankDto } from '@api/models';
import { DEFAULT_HUD_COLORS } from '@shared/charts/hudColors';
import { ladderOption, ladderTiers, queueActivityOption, tierOf } from './lateLeagueCharts';

const colors = DEFAULT_HUD_COLORS;
const rank = (userID: number, league: string | null, mmr: number | null): MatchmakingLadderRankDto => ({
  userID, gamertag: `P${userID}`, league, mmr, rank: null, division: null, leaguePoints: null, losses: null, wins: null, position: null, streak: null,
});

describe('lateLeagueCharts', () => {
  it('takes the rank off a league', () => {
    expect(tierOf('Gold 2')).toBe('Gold');
    expect(tierOf('Placements (1/3)')).toBe('Placements');
    expect(tierOf('Masters')).toBe('Masters');
    expect(tierOf(null)).toBeNull();
    expect(tierOf('  ')).toBeNull();
  });

  it('counts the players in each league, lowest average MMR first, leaving out those with none', () => {
    const tiers = ladderTiers([rank(1, 'Gold 1', 1300), rank(2, 'Gold 3', 1100), rank(3, 'Silver', 900), rank(4, null, 2000), rank(5, 'Placements (1/3)', null)]);
    expect(tiers).toEqual([
      { tier: 'Placements', players: 1, averageMmr: null },
      { tier: 'Silver', players: 1, averageMmr: 900 },
      { tier: 'Gold', players: 2, averageMmr: 1200 },
    ]);
  });

  it('draws a bar a league, the visitor\'s in gold with a pin, and says each league in its tooltip', () => {
    const tiers = ladderTiers([rank(1, 'Gold', 1300), rank(2, 'Silver', 900)]);
    const option = ladderOption(tiers, 'Gold')(colors);
    const series = (option.series as { data: { itemStyle: { color: string } }[]; markPoint?: { data: { coord: number[] }[] } }[])[0];
    expect(series.data[1].itemStyle.color).toBe(colors.gold);
    expect(series.markPoint!.data[0].coord).toEqual([1, 1]);
    expect((option.tooltip as { formatter: (p: unknown) => string }).formatter([{ dataIndex: 0 }])).toBe('<b>Silver</b>: 1 players<br>Average MMR 900');
    expect((ladderOption(tiers, null)(colors).series as { markPoint?: unknown }[])[0].markPoint).toBeUndefined();
  });

  it('draws each night\'s matches as bars and players as a line on its own axis', () => {
    const option = queueActivityOption([{ date: '2026-11-20', matches: 3, players: 6 }, { date: '2026-11-25', matches: 1, players: 2 }])(colors);
    const series = option.series as { name: string; data: number[]; yAxisIndex?: number }[];
    expect(series.map(s => [s.name, s.data, s.yAxisIndex])).toEqual([['Matches', [3, 1], undefined], ['Players', [6, 2], 1]]);
    expect((option.xAxis as { data: string[] }).data).toEqual(['Nov 20', 'Nov 25']);
  });

  it('escapes a league\'s name in its tooltip, as the sheet named it', () => {
    const option = ladderOption(ladderTiers([rank(1, 'Gold & <b>', 900)]), null)(colors);
    expect((option.tooltip as { formatter: (p: unknown) => string }).formatter([{ dataIndex: 0 }])).toBe('<b>Gold &amp; &lt;b&gt;</b>: 1 players<br>Average MMR 900');
  });

  it('puts leagues without an MMR first, by name, and says no MMR for them', () => {
    const tiers = ladderTiers([rank(1, 'Silver', 900), rank(2, 'Unranked', null), rank(3, 'Placements', null)]);
    expect(tiers.map(t => t.tier)).toEqual(['Placements', 'Unranked', 'Silver']);
    expect((ladderOption(tiers, null)(colors).tooltip as { formatter: (p: unknown) => string }).formatter([{ dataIndex: 0 }])).toBe('<b>Placements</b>: 1 players');
  });
});
