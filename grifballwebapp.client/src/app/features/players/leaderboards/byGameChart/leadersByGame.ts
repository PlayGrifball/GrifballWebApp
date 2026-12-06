import { axis, legend } from '@shared/charts/chartTheme';
import type { ChartOption } from '@shared/charts/chart.component';

/** What the leaders by game chart counts. */
export type ByGameMetric = 'goals' | 'kills' | 'gamesPlayed' | 'carrierKills';

/** A player's career in each game, as the charts endpoint gives it. */
export type PlayerByGame = { userID: number; gamertag: string; byGame: { gameVersionName: string | null; goals: number | null; kills: number; gamesPlayed: number; carrierKills: number | null }[] };

/** How many players the chart shows. */
export const BY_GAME_SHOWN = 10;

/** A bar of the chart: a player and their totals in each game. */
export type ByGameBar = { userID: number; gamertag: string; total: number; games: Map<string, number> };

/** The top players on the metric, most first, each with their total split by the game it was earned in. */
export function leadersByGame(players: readonly PlayerByGame[], metric: ByGameMetric): { games: string[]; bars: ByGameBar[] } {
  const bars = players.map(p => {
    const games = new Map<string, number>();
    for (const g of p.byGame) {
      const name = g.gameVersionName ?? 'Unknown game';
      games.set(name, (games.get(name) ?? 0) + (g[metric] ?? 0));
    }
    return { userID: p.userID, gamertag: p.gamertag, total: [...games.values()].reduce((a, b) => a + b, 0), games };
  })
    .filter(b => b.total > 0)
    .sort((a, b) => b.total - a.total || a.gamertag.localeCompare(b.gamertag))
    .slice(0, BY_GAME_SHOWN);
  const games = [...new Set(bars.flatMap(b => [...b.games.keys()]))].sort((a, b) => a.localeCompare(b));
  return { games, bars };
}

/** The leaders as stacked bars, leader on top, a color a game. */
export function leadersByGameOption(data: { games: string[]; bars: ByGameBar[] }): ChartOption {
  return colors => ({
    tooltip: { trigger: 'axis', axisPointer: { type: 'shadow' } },
    legend: legend(colors, { type: 'scroll' }),
    grid: { top: 40, bottom: 8, left: 8, right: 24, containLabel: true },
    xAxis: axis(colors, { type: 'value' }),
    yAxis: axis(colors, { type: 'category', inverse: true, data: data.bars.map(b => b.gamertag), axisLabel: { color: colors.text, fontSize: 15 } }),
    series: data.games.map(game => ({
      name: game, type: 'bar' as const, stack: 'total', barMaxWidth: 22, emphasis: { focus: 'series' as const },
      data: data.bars.map(b => b.games.get(game) ?? 0),
    })),
  });
}
