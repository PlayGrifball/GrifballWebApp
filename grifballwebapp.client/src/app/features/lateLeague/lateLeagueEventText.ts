import type { LateLeagueEventDto, LateLeagueEventMetric } from '@api/models';

/** The metrics an event can rank by, in the order the form lists them, each with its short name. */
export const METRIC_OPTIONS: readonly { readonly value: LateLeagueEventMetric, readonly label: string }[] = [
  { value: 'Wins', label: 'Wins' },
  { value: 'WinPercent', label: 'Win %' },
  { value: 'Goals', label: 'Goals' },
  { value: 'Kills', label: 'Kills' },
  { value: 'CarrierKills', label: 'Stops' },
  { value: 'KdRatio', label: 'K/D' },
  { value: 'MmrGained', label: 'MMR gained' },
  { value: 'Medal', label: 'Medal' },
];

/** A metric's short name (the standings' column heading). */
export function metricLabel(metric: LateLeagueEventMetric): string {
  return METRIC_OPTIONS.find(option => option.value === metric)?.label ?? metric;
}

/** What an event ranks by: its metric, and the medal's name for a medal event. */
export function ranksBy(event: Pick<LateLeagueEventDto, 'metric' | 'medalName'>): string {
  return event.metric === 'Medal' ? `Medal: ${event.medalName ?? 'unknown medal'}` : metricLabel(event.metric);
}

/** The minimum number of games, in words. */
export function minGamesText(minGames: number): string {
  if (minGames === 0)
    return 'no minimum games';
  return minGames === 1 ? 'a minimum of 1 game' : `a minimum of ${minGames} games`;
}

/** A standing's value as its metric shows it: a percent, a ratio, a signed MMR, or a count. */
export function formatValue(metric: LateLeagueEventMetric, value: number): string {
  switch (metric) {
    case 'WinPercent':
      return `${Math.round(value * 10) / 10}%`;
    case 'KdRatio':
      return value.toFixed(2);
    case 'MmrGained':
      return value > 0 ? `+${value}` : `${value}`;
    default:
      return `${value}`;
  }
}
