import type { SeasonPlayerStatDto } from '@api/models';
import { axis, chartNumber, escapeHtml, legend } from '@shared/charts/chartTheme';
import type { ChartOption } from '@shared/charts/chart.component';
import { seriesPalette, withAlpha } from '@shared/charts/hudColors';
import { ratio } from '../seasonPlayerStats/combinePhases';
import { formatMetricValue, type LeaderboardMetric, METRIC_MAP, rankSeasonStats } from '../seasonPlayerStats/seasonLeaderboard';

/** How many players the stat leaders chart shows. */
export const LEADERS_SHOWN = 10;

/** A bar of the stat leaders chart: a ranked player and their value. */
export type LeaderBar = { userID: number; gamertag: string; value: number; valueText: string };

/** The season's top {@link LEADERS_SHOWN} on a stat, best first: ranked players only (a rate needs its minimum games). */
export function statLeaders(rows: SeasonPlayerStatDto[], metric: LeaderboardMetric): LeaderBar[] {
  const def = METRIC_MAP.get(metric)!;
  return rankSeasonStats(rows, metric, 'desc')
    .filter(r => r.rank != null && def.value(r.row) != null)
    .slice(0, LEADERS_SHOWN)
    .map(r => ({ userID: r.row.userID, gamertag: r.row.gamertag, value: def.value(r.row)!, valueText: formatMetricValue(r, metric) }));
}

/** The stat leaders as horizontal bars, the leader at the top in gold. */
export function statLeadersOption(bars: readonly LeaderBar[], label: string): ChartOption {
  // ECharts draws a category axis bottom up: the leader goes last to be on top
  const ordered = [...bars].reverse();
  return colors => ({
    tooltip: { trigger: 'axis', axisPointer: { type: 'shadow' } },
    grid: { top: 10, right: 56, left: 8, bottom: 8, containLabel: true },
    xAxis: axis(colors, { type: 'value' }),
    yAxis: axis(colors, { type: 'category', data: ordered.map(b => b.gamertag), axisLabel: { color: colors.text, fontSize: 15 } }),
    series: [{
      name: label,
      type: 'bar',
      barMaxWidth: 18,
      universalTransition: true,
      data: ordered.map((b, i) => ({ value: b.value, itemStyle: { color: i === ordered.length - 1 ? colors.gold : colors.accent } })),
      label: { show: true, position: 'right', color: colors.text, fontFamily: colors.mono, formatter: (p: { dataIndex: number }) => ordered[p.dataIndex].valueText },
    }],
  });
}

/** A player as the carry/stop chart plots them. */
export type CarryPoint = { userID: number; gamertag: string; teamName: string | null; x: number; y: number; games: number };

/** What the scatter chart plots: goals against stops a game, or kills against deaths a game in a season without goals. */
export type CarryAxes = { x: string; y: string; points: CarryPoint[] };

/**
 * Each player with a game with stats, at their goals and carrier stops a game (bubble: their games). A season whose stats
 * have no goals or stops (a sheet of kills and deaths only) plots kills against deaths a game instead. A game a vote
 * decided has no stats, and one that records no carrier stops has none to count: as on the cards, a rate is over the
 * games it counts, and a player with none of those is left off.
 */
export function carryPoints(rows: SeasonPlayerStatDto[], teamOf: (userID: number) => string | null): CarryAxes {
  const played = rows.filter(r => r.gamesWithStats > 0);
  const hasBall = played.some(r => r.goals > 0 || r.carrierKills > 0);
  const [x, y] = hasBall ? ['Goals per game', 'Carrier stops per game'] : ['Kills per game', 'Deaths per game'];
  return {
    x, y,
    points: played.filter(r => !hasBall || r.stopGames > 0).map(r => ({
      userID: r.userID,
      gamertag: r.gamertag,
      teamName: teamOf(r.userID),
      x: ratio(hasBall ? r.goals : r.kills, r.gamesWithStats, 2),
      y: hasBall ? ratio(r.carrierKills, r.stopGames, 2) : ratio(r.deaths, r.gamesWithStats, 2),
      games: r.gamesWithStats,
    })),
  };
}

/** The carry/stop scatter: a bubble per player, sized by games and colored by team. */
export function carryOption(axes: CarryAxes): ChartOption {
  const teams = [...new Set(axes.points.map(p => p.teamName ?? 'No team'))];
  const maxGames = Math.max(1, ...axes.points.map(p => p.games));
  return colors => {
    const palette = seriesPalette(colors);
    return {
      tooltip: {
        trigger: 'item',
        formatter: (params: unknown) => {
          const point = (params as { data: { point: CarryPoint } }).data.point;
          const team = point.teamName ? ' (' + escapeHtml(point.teamName) + ')' : '';
          return `<b>${escapeHtml(point.gamertag)}</b>${team}<br>`
            + `${axes.x}: ${chartNumber(point.x)}<br>${axes.y}: ${chartNumber(point.y)}<br>${point.games} games`;
        },
      },
      legend: legend(colors, { type: 'scroll' }),
      grid: { top: 44, bottom: 36, left: 16, right: 24, containLabel: true },
      xAxis: axis(colors, { type: 'value' }),
      yAxis: axis(colors, { type: 'value' }),
      series: teams.map((team, i) => ({
        name: team,
        type: 'scatter',
        itemStyle: { color: palette[i % palette.length], opacity: 0.85, borderColor: withAlpha('#000000', 0.4) },
        emphasis: { focus: 'series' },
        data: axes.points.filter(p => (p.teamName ?? 'No team') === team).map(point => ({
          value: [point.x, point.y],
          symbolSize: 8 + 22 * Math.sqrt(point.games / maxGames),
          point,
        })),
      })),
    };
  };
}

/** A team's stat a player-game: its players' totals over their games. */
export type TeamStrength = { teamName: string; goals: number; kills: number; stops: number };

/**
 * Each team's goals, kills and carrier stops per player-game (its players' totals over their games with stats; stops
 * over the games that record them), from the season's lines with a team. Teams in name order.
 */
export function teamStrengths(lines: readonly SeasonPlayerStatDto[]): TeamStrength[] {
  const byTeam = new Map<string, { goals: number; kills: number; stops: number; games: number; stopGames: number }>();
  for (const line of lines) {
    if (line.teamID == null || !line.teamName) continue;
    const team = byTeam.get(line.teamName) ?? { goals: 0, kills: 0, stops: 0, games: 0, stopGames: 0 };
    team.goals += line.goals;
    team.kills += line.kills;
    team.stops += line.carrierKills;
    team.games += line.gamesWithStats;
    team.stopGames += line.stopGames;
    byTeam.set(line.teamName, team);
  }
  return [...byTeam.entries()]
    .filter(([, t]) => t.games > 0)
    .sort(([a], [b]) => a.localeCompare(b))
    .map(([teamName, t]) => ({
      teamName,
      goals: ratio(t.goals, t.games, 2),
      kills: ratio(t.kills, t.games, 2),
      // A team whose games record no carrier stops has none to show
      stops: t.stopGames > 0 ? ratio(t.stops, t.stopGames, 2) : 0,
    }));
}

/** The teams side by side, a group of bars each: goals, kills and stops a player-game. */
export function teamStrengthOption(teams: readonly TeamStrength[]): ChartOption {
  return colors => ({
    tooltip: { trigger: 'axis', axisPointer: { type: 'shadow' } },
    legend: {},
    // A long team name is cut short under its bars (the tooltip has it whole) rather than running into the next
    xAxis: axis(colors, { type: 'category', data: teams.map(t => t.teamName), axisLabel: { interval: 0, rotate: teams.length > 6 ? 30 : 0, width: 84, overflow: 'truncate' } }),
    yAxis: axis(colors, { type: 'value' }),
    series: [
      { name: 'Goals', type: 'bar', barGap: '10%', data: teams.map(t => t.goals) },
      { name: 'Kills', type: 'bar', data: teams.map(t => t.kills) },
      { name: 'Carrier stops', type: 'bar', data: teams.map(t => t.stops) },
    ],
  });
}

