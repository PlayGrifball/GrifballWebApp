import { axis, escapeHtml } from '@shared/charts/chartTheme';
import type { ChartOption } from '@shared/charts/chart.component';
import { seriesPalette } from '@shared/charts/hudColors';

/** A team's place and wins after each week, as the standings race gives them. */
export type RaceTeam = { teamID: number; teamName: string; places: number[]; wins: number[] };

/** The standings week by week as a bump chart: a line a team through its places, its name at the end, first at the top. */
export function standingsRaceOption(weeks: readonly number[], teams: readonly RaceTeam[]): ChartOption {
  return colors => {
    const palette = seriesPalette(colors);
    return {
      tooltip: {
        trigger: 'item',
        formatter: (p: unknown) => {
          const { seriesIndex, dataIndex } = p as { seriesIndex: number; dataIndex: number };
          const team = teams[seriesIndex];
          return `<b>${escapeHtml(team.teamName)}</b><br>Week ${weeks[dataIndex]}: #${team.places[dataIndex]}, ${team.wins[dataIndex]} wins`;
        },
      },
      legend: { show: false },
      grid: { left: 16, right: 180, top: 16, bottom: 24, containLabel: true },
      xAxis: axis(colors, { type: 'category', boundaryGap: false, data: weeks.map(w => `Week ${w}`), splitLine: { show: true, lineStyle: { color: colors.hairline } } }),
      yAxis: axis(colors, {
        type: 'value', inverse: true, min: 1, max: Math.max(1, teams.length), interval: 1,
        axisLabel: { formatter: (value: number) => `#${value}`, color: colors.muted },
      }),
      series: teams.map((team, i) => {
        const color = palette[i % palette.length];
        return {
          name: team.teamName, type: 'line' as const, smooth: 0.3, symbolSize: 10, data: team.places,
          lineStyle: { width: 4, color }, itemStyle: { color },
          emphasis: { focus: 'series' as const },
          endLabel: { show: true, formatter: '{a}', color, fontFamily: colors.font, fontWeight: 700, fontSize: 14 },
        };
      }),
    };
  };
}

/** The race in words: each team's place week by week through the regular season. */
export function describeRace(weeks: readonly number[], teams: readonly RaceTeam[]): string {
  return `Regular-season standings after each of ${weeks.length} weeks: ` + teams.map(t => t.teamName + ' ' + t.places.map(p => `#${p}`).join(', ')).join('; ');
}
