import type { DayOfWeek, SignupResponseDto } from '@api/models';
import { axis, fade } from '@shared/charts/chartTheme';
import type { ChartOption } from '@shared/charts/chart.component';
import { toLeagueInput } from '@shared/leagueTime';

/** The week as the availability chart lists it, Monday first. */
export const WEEK: DayOfWeek[] = ['Monday', 'Tuesday', 'Wednesday', 'Thursday', 'Friday', 'Saturday', 'Sunday'];

/** How many signups can play each day and time: the times in order, and a count per day and time. */
export type Availability = { times: string[]; counts: number[][] };

/** Each day and time a signup offers (its checked timeslots), and how many signups can play then. */
export function availability(signups: readonly SignupResponseDto[]): Availability {
  const times = [...new Set(signups.flatMap(s => s.timeslots.map(t => t.time)))].sort((a, b) => a.localeCompare(b));
  const counts = WEEK.map(() => times.map(() => 0));
  for (const signup of signups)
    for (const slot of signup.timeslots)
      if (slot.isChecked) counts[WEEK.indexOf(slot.dayOfWeek)][times.indexOf(slot.time)]++;
  return { times, counts };
}

/** A timeslot's time ("20:30:00") as people say it: "8:30 PM", "9 PM". */
export function timeLabel(time: string): string {
  const [hours, minutes] = time.split(':').map(Number);
  const hour = hours % 12 || 12;
  const half = hours < 12 ? 'AM' : 'PM';
  return minutes ? `${hour}:${String(minutes).padStart(2, '0')} ${half}` : `${hour} ${half}`;
}

/** The availability in words: how many signed up, and the day and time most of them can play. */
export function describeAvailability(data: Availability, total: number): string {
  let best = { day: 0, time: 0, count: 0 };
  data.counts.forEach((row, day) => row.forEach((count, time) => {
    if (count > best.count) best = { day, time, count };
  }));
  const most = best.count > 0 ? ` Most can play ${WEEK[best.day]} at ${timeLabel(data.times[best.time])}: ${best.count}.` : '';
  return `When the ${total} signups can play, by day and time.${most}`;
}

/** The availability as a heatmap: a row a day, a column a time, each cell the signups who can play then. */
export function availabilityOption(data: Availability, total: number): ChartOption {
  const cells = data.counts.flatMap((row, day) => row.map((count, time) => [time, day, count]));
  const max = Math.max(1, ...cells.map(c => c[2]));
  return colors => ({
    tooltip: {
      formatter: (p: unknown) => {
        const [time, day, count] = (p as { value: number[] }).value;
        return `${WEEK[day]} ${timeLabel(data.times[time])}: <b>${count}</b> of ${total} can play`;
      },
    },
    grid: { top: 8, bottom: 64, left: 8, right: 16, containLabel: true },
    xAxis: axis(colors, { type: 'category', data: data.times.map(timeLabel), splitArea: { show: false } }),
    yAxis: axis(colors, { type: 'category', data: WEEK.map(d => d.slice(0, 3)), inverse: true, axisLabel: { color: colors.text } }),
    visualMap: {
      min: 0, max, calculable: true, orient: 'horizontal', left: 'center', bottom: 0, itemHeight: 220,
      textStyle: { color: colors.muted, fontFamily: colors.font },
      inRange: { color: [colors.hairline, colors.accent, colors.gold] },
    },
    series: [{
      type: 'heatmap',
      data: cells,
      label: { show: true, color: colors.text, fontFamily: colors.mono, fontSize: 12 },
      itemStyle: { borderColor: 'rgba(0,0,0,.35)', borderWidth: 2 },
      emphasis: { itemStyle: { borderColor: colors.text } },
    }],
  });
}

/** Signups added up day by day (league time) from the first: day N's value is how many had signed up by the end of it. */
export function cumulativeByDay(timestamps: readonly string[]): number[] {
  if (timestamps.length === 0) return [];
  const days = timestamps.map(t => Math.floor(Date.parse(toLeagueInput(t).slice(0, 10) + 'T00:00:00Z') / 86_400_000));
  const first = Math.min(...days);
  const perDay = new Array<number>(Math.max(...days) - first + 1).fill(0);
  for (const day of days) perDay[day - first]++;
  let total = 0;
  return perDay.map(count => (total += count));
}

/** Signups coming in, day by day since the first, this season's against the season before's when there is one. */
export function signupsOverTimeOption(current: readonly number[], previous: readonly number[] | null, previousName: string | null): ChartOption {
  const length = Math.max(current.length, previous?.length ?? 0);
  return colors => ({
    tooltip: { trigger: 'axis' },
    legend: {},
    xAxis: axis(colors, { type: 'category', boundaryGap: false, data: Array.from({ length }, (_, i) => `Day ${i + 1}`) }),
    yAxis: axis(colors, { type: 'value', minInterval: 1 }),
    series: [
      { name: 'This season', type: 'line', smooth: 0.3, showSymbol: current.length < 30, lineStyle: { width: 3 }, data: [...current], areaStyle: { color: fade(colors.accent, 0.25) } },
      ...(previous && previousName ? [{
        name: previousName, type: 'line' as const, smooth: 0.3, showSymbol: false, data: [...previous],
        lineStyle: { type: 'dashed' as const, color: colors.muted }, itemStyle: { color: colors.muted },
      }] : []),
    ],
  });
}
