import { axis } from '@shared/charts/chartTheme';
import type { ChartOption } from '@shared/charts/chart.component';
import { teamHues } from './matchReplay/replayCourt';

/** A game of a series as the series flow draws it: its label and each side's score. */
export type FlowGame = { label: string; home: number; away: number };

/** A stat both sides of a match have, as the head to head draws it. */
export type SideStat = { label: string; home: number; away: number };

/**
 * A chart of two sides, mirrored: the first side's bars to the left and the second's to the right, each in its color (a
 * season match's home side is red and its away side blue). Each row is a category (a game, a stat).
 */
function mirrored(rows: readonly { label: string; home: number; away: number }[], homeName: string, awayName: string, showZero: boolean, hues: readonly ['red' | 'blue', 'red' | 'blue'] = ['red', 'blue']): ChartOption {
  // Room past the longest bar for its number
  const max = Math.ceil(1.2 * Math.max(1, ...rows.flatMap(r => [r.home, r.away])));
  return colors => ({
    tooltip: {
      trigger: 'axis',
      axisPointer: { type: 'shadow' },
      valueFormatter: value => String(Math.abs(Number(value))),
    },
    legend: { data: [homeName, awayName] },
    grid: { top: 40, bottom: 8, left: 8, right: 16, containLabel: true },
    // The padded ends aren't round numbers: no label of their own beside the last round one
    xAxis: axis(colors, { type: 'value', min: -max, max, axisLabel: { formatter: (value: number) => String(Math.abs(value)), showMinLabel: false, showMaxLabel: false } }),
    yAxis: axis(colors, { type: 'category', data: rows.map(r => r.label), inverse: true, axisLabel: { color: colors.text, fontSize: 15 } }),
    series: [
      {
        name: homeName, type: 'bar', stack: 'sides', barMaxWidth: 28, itemStyle: { color: colors[hues[0]] },
        data: rows.map(r => -r.home),
        label: { show: true, position: 'left', color: colors.text, fontFamily: colors.mono, formatter: (p: { value: unknown }) => labelOf(p.value, showZero) },
      },
      {
        name: awayName, type: 'bar', stack: 'sides', barMaxWidth: 28, itemStyle: { color: colors[hues[1]] },
        data: rows.map(r => r.away),
        label: { show: true, position: 'right', color: colors.text, fontFamily: colors.mono, formatter: (p: { value: unknown }) => labelOf(p.value, showZero) },
      },
    ],
  });
}

function labelOf(value: unknown, showZero: boolean): string {
  const n = Math.abs(Number(value));
  return n === 0 && !showZero ? '' : String(n);
}

/** The series game by game, each side's score as a bar toward it: who took which game at a glance. */
export function seriesFlowOption(games: readonly FlowGame[], homeName: string, awayName: string): ChartOption {
  return mirrored(games, homeName, awayName, false);
}

/** The games of a series with both scores, in order, as the series flow draws them. */
export function flowGames(games: readonly { matchNumber: number; homeScore?: number | null; awayScore?: number | null }[]): FlowGame[] {
  return [...games]
    .filter(g => g.homeScore != null && g.awayScore != null)
    .sort((a, b) => a.matchNumber - b.matchNumber)
    .map(g => ({ label: `Game ${g.matchNumber}`, home: g.homeScore!, away: g.awayScore! }));
}

/** The two sides' totals stat by stat, mirrored. `teams`: the sides are one game's teams, by team ID, in the game's colors. */
export function headToHeadOption(stats: readonly SideStat[], homeName: string, awayName: string, teams = false): ChartOption {
  return mirrored(stats, homeName, awayName, true, teams ? teamHues : undefined);
}

/** A series player's line, as far as the head to head reads it. */
type SeriesPlayerLine = { kills: number; deaths: number; assists: number; bombScores: number };

/** Each side's kills, deaths, assists and goals over a series' players. */
export function seriesSideStats(home: readonly SeriesPlayerLine[], away: readonly SeriesPlayerLine[]): SideStat[] {
  const sum = (players: readonly SeriesPlayerLine[], stat: (p: SeriesPlayerLine) => number) => players.reduce((total, p) => total + stat(p), 0);
  return [
    { label: 'Goals', home: sum(home, p => p.bombScores), away: sum(away, p => p.bombScores) },
    { label: 'Kills', home: sum(home, p => p.kills), away: sum(away, p => p.kills) },
    { label: 'Deaths', home: sum(home, p => p.deaths), away: sum(away, p => p.deaths) },
    { label: 'Assists', home: sum(home, p => p.assists), away: sum(away, p => p.assists) },
  ];
}

/** What a chart of two sides says to a screen reader: each row's two values. */
export function describeSides(title: string, rows: readonly { label: string; home: number; away: number }[], homeName: string, awayName: string): string {
  return `${title}, ${homeName} against ${awayName}: ` + rows.map(r => `${r.label} ${r.home} to ${r.away}`).join(', ');
}

/** A Halo match player's line, as far as the head to head reads it. */
type MatchPlayerLine = {
  goals: number | null; kills: number; deaths: number; assists: number; damageDealt: number; meleeKills: number;
  medals: readonly { count: number }[];
};

/** Two teams' totals over one Halo match: goals, kills, deaths, assists, damage (in hundreds), melee kills and medals. */
export function matchSideStats(home: readonly MatchPlayerLine[], away: readonly MatchPlayerLine[]): SideStat[] {
  const sum = (players: readonly MatchPlayerLine[], stat: (p: MatchPlayerLine) => number) => players.reduce((total, p) => total + stat(p), 0);
  const both = (label: string, stat: (p: MatchPlayerLine) => number): SideStat => ({ label, home: Math.round(sum(home, stat)), away: Math.round(sum(away, stat)) });
  return [
    both('Goals', p => p.goals ?? 0),
    both('Kills', p => p.kills),
    both('Deaths', p => p.deaths),
    both('Assists', p => p.assists),
    both('Damage /100', p => p.damageDealt / 100),
    both('Melee kills', p => p.meleeKills),
    both('Medals', p => p.medals.reduce((total, m) => total + m.count, 0)),
  ];
}
