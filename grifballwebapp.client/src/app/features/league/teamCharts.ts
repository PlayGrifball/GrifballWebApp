import type { SeasonPlayerStatDto, TeamHistorySeasonDto } from '@api/models';
import { axis, escapeHtml, legend } from '@shared/charts/chartTheme';
import type { ChartOption } from '@shared/charts/chart.component';
import { withAlpha } from '@shared/charts/hudColors';

/** A season of a franchise as its chart draws it. */
export type FranchiseSeason = { name: string; wins: number; losses: number; winPercent: number | null; titles: string[] };

/** The franchise's seasons oldest first (the history lists them newest first), each with its record and titles. */
export function franchiseSeasons(seasons: readonly TeamHistorySeasonDto[]): FranchiseSeason[] {
  return [...seasons]
    .sort((a, b) => a.season.start.localeCompare(b.season.start) || a.season.seasonID - b.season.seasonID)
    .map(s => ({
      name: s.season.seasonName,
      wins: s.wins,
      losses: s.losses,
      winPercent: s.wins + s.losses > 0 ? Math.round(1000 * s.wins / (s.wins + s.losses)) / 10 : null,
      titles: s.titles,
    }));
}

/** The franchise season by season: wins and losses stacked, its win percentage as a line, a star over each title season. */
export function franchiseOption(seasons: readonly FranchiseSeason[]): ChartOption {
  return colors => ({
    tooltip: {
      trigger: 'axis',
      formatter: (params: unknown) => {
        const index = (params as { dataIndex: number }[])[0].dataIndex;
        const season = seasons[index];
        const record = `${season.wins}-${season.losses}` + (season.winPercent == null ? '' : ` (${season.winPercent}%)`);
        const titles = season.titles.length ? `<br>★ ${season.titles.map(escapeHtml).join(', ')}` : '';
        return `<b>${escapeHtml(season.name)}</b><br>${record}${titles}`;
      },
    },
    legend: {},
    xAxis: axis(colors, { type: 'category', data: seasons.map(s => s.name), axisLabel: { hideOverlap: true } }),
    yAxis: [
      axis(colors, { type: 'value', minInterval: 1 }),
      axis(colors, { type: 'value', max: 100, splitLine: { show: false }, axisLabel: { formatter: '{value}%' } }),
    ],
    series: [
      { name: 'Wins', type: 'bar', stack: 'record', barMaxWidth: 36, data: seasons.map(s => s.wins), itemStyle: { color: colors.green } },
      { name: 'Losses', type: 'bar', stack: 'record', barMaxWidth: 36, data: seasons.map(s => s.losses), itemStyle: { color: withAlpha(colors.red, 0.7) } },
      {
        name: 'Win %', type: 'line', yAxisIndex: 1, smooth: 0.3, connectNulls: true, symbolSize: 7,
        data: seasons.map(s => s.winPercent), itemStyle: { color: colors.gold }, lineStyle: { width: 3 },
        markPoint: {
          symbol: 'pin', symbolSize: 40, itemStyle: { color: colors.gold },
          label: { formatter: '★', color: '#111', fontSize: 16 },
          data: seasons
            .map((s, i) => ({ s, i }))
            .filter(({ s }) => s.titles.length > 0)
            .map(({ s, i }) => ({ name: s.titles.join(', '), coord: [i, s.winPercent ?? 100] })),
        },
      },
    ],
  });
}

/** What the roster share chart counts. */
export type ShareStat = 'goals' | 'kills' | 'carrierKills';

/** A player's share of the team's goals (or kills, or stops): those with any, most first. */
export function rosterShares(players: readonly SeasonPlayerStatDto[], stat: ShareStat): { name: string; userID: number; value: number }[] {
  const byUser = new Map<number, { name: string; value: number }>();
  for (const line of players) {
    const player = byUser.get(line.userID) ?? { name: line.gamertag, value: 0 };
    player.value += line[stat];
    byUser.set(line.userID, player);
  }
  return [...byUser.entries()]
    .map(([userID, p]) => ({ userID, name: p.name, value: p.value }))
    .filter(p => p.value > 0)
    .sort((a, b) => b.value - a.value || a.name.localeCompare(b.name));
}

/** The team's total of a stat as a donut, a slice per player. */
export function rosterShareOption(shares: readonly { name: string; value: number }[], unit: string): ChartOption {
  return colors => ({
    tooltip: { trigger: 'item', formatter: (p: unknown) => {
      const slice = p as { name: string; value: number; percent: number };
      return `${escapeHtml(slice.name)}: ${slice.value} ${unit} (${slice.percent}%)`;
    } },
    legend: legend(colors, { type: 'scroll', top: 'auto', bottom: 0 }),
    series: [{
      type: 'pie',
      radius: ['40%', '62%'],
      center: ['50%', '46%'],
      padAngle: 2,
      itemStyle: { borderColor: 'transparent' },
      label: { color: colors.text, fontFamily: colors.font, formatter: '{d}%' },
      data: shares.map(s => ({ name: s.name, value: s.value })),
    }],
  });
}
