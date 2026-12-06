import { axis } from '@shared/charts/chartTheme';
import type { ChartOption } from '@shared/charts/chart.component';

/** A season's size, as the season history gives it. */
export type SeasonSize = { start: string; gameVersionName: string | null; players: number };

/** Players a year by game, as playersByYear gives them. */
export type PlayersByYear = { years: string[]; games: string[]; players: Map<string, number[]> };

/** Players a year by game: the years in order (gaps filled), the games, and each game's players a year. */
export function playersByYear(seasons: readonly SeasonSize[]): PlayersByYear {
  if (seasons.length === 0) return { years: [], games: [], players: new Map() };
  const yearOf = (s: SeasonSize) => new Date(s.start).getUTCFullYear();
  const first = Math.min(...seasons.map(yearOf));
  const last = Math.max(...seasons.map(yearOf));
  const years = Array.from({ length: last - first + 1 }, (_, i) => String(first + i));
  const games = [...new Set(seasons.map(s => s.gameVersionName ?? 'Other'))].sort((a, b) => a.localeCompare(b));
  const players = new Map(games.map(g => [g, years.map(() => 0)]));
  for (const s of seasons)
    players.get(s.gameVersionName ?? 'Other')![yearOf(s) - first] += s.players;
  return { years, games, players };
}

/** Grifball through the years: player-seasons a year, stacked by game. */
export function leagueHistoryOption(data: PlayersByYear): ChartOption {
  return colors => ({
    tooltip: { trigger: 'axis' },
    legend: { type: 'scroll' },
    xAxis: axis(colors, { type: 'category', boundaryGap: false, data: data.years }),
    yAxis: axis(colors, { type: 'value', name: 'Players', minInterval: 1 }),
    series: data.games.map(game => ({
      name: game, type: 'line' as const, stack: 'players', smooth: 0.3, showSymbol: false,
      areaStyle: { opacity: 0.55 }, lineStyle: { width: 1.5 }, emphasis: { focus: 'series' as const },
      data: data.players.get(game)!,
    })),
  });
}

/** The years in words: each year's players across its games. */
export function describeHistory(data: PlayersByYear): string {
  const totals = data.years.map((year, i) => year + ' ' + data.games.reduce((total, game) => total + data.players.get(game)![i], 0));
  return `Players a year across ${data.games.join(', ')}: ${totals.join(', ')}`;
}
