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
      axis(colors, { type: 'value' }),
      axis(colors, { type: 'value', max: 100, splitLine: { show: false }, axisLabel: { formatter: '{value}%' } }),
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

/** A career's totals, as far as the play style chart reads them (a GameCareerSummaryDto). */
export type CareerRates = {
  gamesPlayed: number; gamesDecidedByVote: number; wins: number; losses: number; kills: number; assists: number; punches: number | null;
  /** The server's goals and carrier stops a game, over the games that keep them (null: none do). */
  goalsPerGame: number | null; stopsPerGame: number | null;
};

/** A spoke of the play style chart: the player's rate, the league's, and how they compare (50: average, 100: twice). */
export type StyleSpoke = { name: string; player: number; league: number; score: number };

/**
 * How a player plays, against the league as a whole: each rate a game (and win percentage) as a share of the league's,
 * 50 the league's average and 100 twice it or more. A stat the player's games or the league's don't keep is left out.
 * Rates are a game with a box score, as the server counts them: goals and carrier stops are its own (over the games that
 * keep them), and kills, assists and punches leave out the games decided by vote, which have no box score.
 */
export function playStyle(player: CareerRates, league: CareerRates): StyleSpoke[] {
  const perGame = (total: number | null, career: CareerRates) => {
    const boxScores = career.gamesPlayed - career.gamesDecidedByVote;
    return total == null || boxScores <= 0 ? null : total / boxScores;
  };
  const winRate = (career: CareerRates) => career.wins + career.losses === 0 ? null : 100 * career.wins / (career.wins + career.losses);
  const spokes: [string, number | null, number | null][] = [
    ['Kills / G', perGame(player.kills, player), perGame(league.kills, league)],
    ['Goals / G', player.goalsPerGame, league.goalsPerGame],
    ['Carrier stops / G', player.stopsPerGame, league.stopsPerGame],
    ['Assists / G', perGame(player.assists, player), perGame(league.assists, league)],
    ['Punches / G', perGame(player.punches, player), perGame(league.punches, league)],
    ['Win %', winRate(player), winRate(league)],
  ];
  return spokes
    .filter((s): s is [string, number, number] => s[1] != null && s[2] != null && s[2] > 0)
    .map(([name, mine, theirs]) => ({ name, player: round2(mine), league: round2(theirs), score: Math.min(100, Math.round(50 * mine / theirs)) }));
}

/** The play style as a radar: the player's shape filled, the league's average a dashed ring at the middle. */
export function playStyleOption(spokes: readonly StyleSpoke[], name: string): ChartOption {
  return colors => ({
    tooltip: {
      trigger: 'item',
      formatter: () => spokes.map(s => `${s.name}: <b>${s.player}</b> (league ${s.league})`).join('<br>'),
    },
    legend: { bottom: 0, top: 'auto', data: [name, 'League average'] },
    radar: {
      indicator: spokes.map(s => ({ name: s.name, max: 100 })),
      radius: '62%',
      axisName: { color: colors.text, fontFamily: colors.font, fontSize: 14 },
      splitLine: { lineStyle: { color: colors.border } },
      splitArea: { areaStyle: { color: ['transparent'] } },
      axisLine: { lineStyle: { color: colors.hairline } },
    },
    series: [{
      type: 'radar',
      symbolSize: 6,
      data: [
        { name, value: spokes.map(s => s.score), areaStyle: { color: withAlpha(colors.accent, 0.3) }, lineStyle: { width: 3, color: colors.accent }, itemStyle: { color: colors.accent } },
        { name: 'League average', value: spokes.map(() => 50), lineStyle: { type: 'dashed', color: colors.muted }, itemStyle: { color: colors.muted }, symbol: 'none' },
      ],
    }],
  });
}

/** A change with its sign: +25, -10, 0. */
export function signed(change: number): string {
  return change > 0 ? `+${change}` : String(change);
}

/** A change of a player's MMR, as the MMR history gives it. */
export type MmrPoint = { at: string; mmr: number; change: number; kind: 'Game' | 'Adjustment' | 'LowPriority' | 'Merge' };

/** What a change no game made was, as the chart pins and tells it. */
const NOT_A_GAME: Record<Exclude<MmrPoint['kind'], 'Game'>, { pin: string; said: string }> = {
  Adjustment: { pin: 'Adjustment', said: 'staff adjustment' },
  LowPriority: { pin: 'Low priority', said: 'low-priority forfeit' },
  Merge: { pin: 'Merge', said: 'accounts merged' },
};

/** The MMR over time as a step line, from where it started, each change no game made (staff's, a forfeit, a merge) pinned with its change. */
export function mmrHistoryOption(start: number, points: readonly MmrPoint[]): ChartOption {
  const first = points[0];
  const line = [...(first ? [[Date.parse(first.at) - 1, start]] : []), ...points.map(p => [Date.parse(p.at), p.mmr])];
  return colors => ({
    tooltip: {
      trigger: 'axis',
      formatter: (params: unknown) => {
        const [time, mmr] = (params as { value: number[] }[])[0].value;
        const point = points.find(p => Date.parse(p.at) === time);
        const what = point && point.kind !== 'Game' ? ', ' + NOT_A_GAME[point.kind].said : '';
        const change = point ? ` (${signed(point.change)}${what})` : '';
        return `${new Date(time).toLocaleDateString('en-US', { month: 'short', day: 'numeric', year: 'numeric' })}<br>MMR <b>${mmr}</b>${change}`;
      },
    },
    grid: { top: 24, bottom: 8, left: 8, right: 16, containLabel: true },
    xAxis: axis(colors, { type: 'time' }),
    yAxis: axis(colors, { type: 'value', scale: true }),
    dataZoom: [{ type: 'inside' }],
    series: [{
      type: 'line', step: 'end', showSymbol: false, data: line,
      lineStyle: { width: 2.5, color: colors.accent }, itemStyle: { color: colors.accent }, areaStyle: { color: fade(colors.accent, 0.25) },
      markPoint: {
        symbolSize: 40, itemStyle: { color: colors.gold },
        label: { color: '#111', fontFamily: colors.font, fontWeight: 700 },
        data: points.flatMap(p => p.kind === 'Game' ? [] : [{
          name: NOT_A_GAME[p.kind].pin, coord: [Date.parse(p.at), p.mmr], value: signed(p.change),
        }]),
      },
    }],
  });
}

/** A night a player played on, and how many games. */
export type ActivityDay = { date: string; games: number };

/** The years a player played in, latest first. */
export function activityYears(days: readonly ActivityDay[]): number[] {
  return [...new Set(days.map(d => Number(d.date.slice(0, 4))))].sort((a, b) => b - a);
}

/** A year of a player's nights as a calendar, each day colored by its games. */
export function activityOption(days: readonly ActivityDay[], year: number): ChartOption {
  const inYear = days.filter(d => d.date.startsWith(`${year}-`));
  const max = Math.max(1, ...inYear.map(d => d.games));
  return colors => ({
    tooltip: {
      formatter: (p: unknown) => {
        const [date, games] = (p as { value: [string, number] }).value;
        return `${date}: <b>${games}</b> ${games === 1 ? 'game' : 'games'}`;
      },
    },
    visualMap: { min: 0, max, show: false, inRange: { color: [withAlpha(colors.accent, 0.25), colors.accent, colors.gold] } },
    calendar: {
      range: String(year), top: 32, left: 36, right: 8, bottom: 4, cellSize: ['auto', 18],
      itemStyle: { color: withAlpha(colors.hairline, 0.6), borderColor: 'rgba(0,0,0,.45)', borderWidth: 2 },
      splitLine: { lineStyle: { color: colors.border } },
      dayLabel: { color: colors.muted, fontFamily: colors.font, nameMap: ['', 'M', '', 'W', '', 'F', ''] },
      monthLabel: { color: colors.muted, fontFamily: colors.font },
      yearLabel: { show: false },
    },
    series: [{ type: 'heatmap', coordinateSystem: 'calendar', data: inYear.map(d => [d.date, d.games]) }],
  });
}
