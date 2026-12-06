import type { PlayerSeasonStatDetailDto } from '@api/models';
import { axis, fade } from '@shared/charts/chartTheme';
import type { ChartOption } from '@shared/charts/chart.component';
import { withAlpha } from '@shared/charts/hudColors';

/** A season of a player's career, all its lines (regular season, playoffs, stints, teams) added up. */
export type CareerSeason = {
  seasonID: number;
  name: string;
  start: string;
  kd: number | null;
  goalsPerGame: number | null;
  winPercent: number | null;
  gamesPlayed: number;
};

const round2 = (value: number) => Math.round(value * 100) / 100;

/**
 * The player's seasons in order, each one's lines added up: K/D, goals a game and win percentage over the season as a
 * whole. A season with no games counted (a sheet with only totals of other things) is left out: it has no rates.
 */
export function careerSeasons(lines: readonly PlayerSeasonStatDetailDto[]): CareerSeason[] {
  const bySeason = new Map<number, { line: PlayerSeasonStatDetailDto; kills: number; deaths: number; goals: number; games: number; wins: number; losses: number }>();
  for (const line of lines) {
    const total = bySeason.get(line.season.seasonID) ?? { line, kills: 0, deaths: 0, goals: 0, games: 0, wins: 0, losses: 0 };
    total.kills += line.kills;
    total.deaths += line.deaths;
    total.goals += line.goals;
    total.games += line.gamesPlayed;
    total.wins += line.wins;
    total.losses += line.losses;
    bySeason.set(line.season.seasonID, total);
  }
  return [...bySeason.values()]
    .filter(s => s.games > 0)
    .sort((a, b) => a.line.season.start.localeCompare(b.line.season.start) || a.line.season.seasonID - b.line.season.seasonID)
    .map(s => ({
      seasonID: s.line.season.seasonID,
      name: s.line.season.seasonName,
      start: s.line.season.start,
      kd: s.deaths > 0 ? round2(s.kills / s.deaths) : null,
      goalsPerGame: round2(s.goals / s.games),
      winPercent: s.wins + s.losses > 0 ? Math.round(1000 * s.wins / (s.wins + s.losses)) / 10 : null,
      gamesPlayed: s.games,
    }));
}

/** The career arc: K/D and goals a game as lines and win percentage as bars, season by season. */
export function careerArcOption(seasons: readonly CareerSeason[]): ChartOption {
  return colors => ({
    tooltip: { trigger: 'axis' },
    legend: {},
    xAxis: axis(colors, { type: 'category', data: seasons.map(s => s.name), boundaryGap: true, axisLabel: { interval: 'auto', hideOverlap: true } }),
    yAxis: [
      axis(colors, { type: 'value', name: 'K/D · Goals/G' }),
      axis(colors, { type: 'value', name: 'Win %', max: 100, splitLine: { show: false } }),
    ],
    dataZoom: seasons.length > 16 ? [{ type: 'inside', startValue: seasons.length - 16 }] : [],
    series: [
      {
        name: 'K/D', type: 'line', smooth: 0.3, symbolSize: 8, lineStyle: { width: 3 }, connectNulls: true,
        data: seasons.map(s => s.kd), areaStyle: { color: fade(colors.accent) }, z: 3,
      },
      { name: 'Goals per game', type: 'line', smooth: 0.3, symbolSize: 8, lineStyle: { width: 3 }, data: seasons.map(s => s.goalsPerGame), z: 3 },
      {
        name: 'Win %', type: 'bar', yAxisIndex: 1, barMaxWidth: 18, z: 1,
        data: seasons.map(s => s.winPercent), itemStyle: { color: withAlpha(colors.gold, 0.35) },
      },
    ],
  });
}
