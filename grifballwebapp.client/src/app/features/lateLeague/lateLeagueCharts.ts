import type { MatchmakingLadderRankDto } from '@api/models';
import { axis, escapeHtml } from '@shared/charts/chartTheme';
import type { ChartOption } from '@shared/charts/chart.component';
import { withAlpha } from '@shared/charts/hudColors';

/** A league of the ladder ("Gold", "Placements") and how many players finished in it. */
export type LadderTier = { tier: string; players: number; averageMmr: number | null };

/** A ladder league without its rank: "Gold 2" and "Gold" are Gold, "Placements (1/3)" is Placements. */
export function tierOf(league: string | null): string | null {
  const paren = league?.indexOf('(') ?? -1;
  const words = (paren >= 0 ? league!.slice(0, paren) : league ?? '').trim().split(/\s+/);
  if (words.length > 1 && /^\d+$/.test(words[words.length - 1])) words.pop();
  return words.join(' ') || null;
}

/**
 * The ladder's leagues and how many players are in each, lowest first: ordered by their players' average MMR, as the
 * sheets name their leagues their own way. Players without a league are left out.
 */
export function ladderTiers(ladder: readonly MatchmakingLadderRankDto[]): LadderTier[] {
  const tiers = new Map<string, { players: number; mmr: number; withMmr: number }>();
  for (const row of ladder) {
    const tier = tierOf(row.league);
    if (!tier) continue;
    const t = tiers.get(tier) ?? { players: 0, mmr: 0, withMmr: 0 };
    t.players++;
    if (row.mmr != null) {
      t.mmr += row.mmr;
      t.withMmr++;
    }
    tiers.set(tier, t);
  }
  return [...tiers.entries()]
    .map(([tier, t]) => ({ tier, players: t.players, averageMmr: t.withMmr ? Math.round(t.mmr / t.withMmr) : null }))
    .sort((a, b) => (a.averageMmr ?? -Infinity) - (b.averageMmr ?? -Infinity) || a.tier.localeCompare(b.tier));
}

/** The ladder's leagues as bars, lowest to highest, the visitor's own league in gold with a pin. */
export function ladderOption(tiers: readonly LadderTier[], mine: string | null): ChartOption {
  const mineAt = tiers.findIndex(t => t.tier === mine);
  return colors => ({
    tooltip: {
      trigger: 'axis', axisPointer: { type: 'shadow' },
      formatter: (params: unknown) => {
        const tier = tiers[(params as { dataIndex: number }[])[0].dataIndex];
        const mmr = tier.averageMmr == null ? '' : `<br>Average MMR ${tier.averageMmr}`;
        return `<b>${escapeHtml(tier.tier)}</b>: ${tier.players} players${mmr}`;
      },
    },
    grid: { top: 36, bottom: 8, left: 8, right: 16, containLabel: true },
    xAxis: axis(colors, { type: 'category', data: tiers.map(t => t.tier), axisLabel: { color: colors.text, interval: 0, hideOverlap: false } }),
    yAxis: axis(colors, { type: 'value', minInterval: 1, name: 'Players' }),
    series: [{
      type: 'bar', barMaxWidth: 64,
      data: tiers.map((t, i) => ({ value: t.players, itemStyle: { color: i === mineAt ? colors.gold : withAlpha(colors.accent, 0.75) } })),
      markPoint: mineAt < 0 ? undefined : {
        symbol: 'pin', symbolSize: 44, itemStyle: { color: colors.gold },
        label: { formatter: 'You', color: '#111', fontWeight: 700, fontFamily: colors.font },
        data: [{ name: 'You', coord: [mineAt, tiers[mineAt].players] }],
      },
    }],
  });
}

/** A night of Late League, as the activity endpoint gives it. */
export type LateLeagueNight = { date: string; matches: number; players: number };

/** Late League night by night: matches as bars, players as a line on their own axis. */
export function queueActivityOption(nights: readonly LateLeagueNight[]): ChartOption {
  const label = (date: string) => new Date(`${date}T12:00:00Z`).toLocaleDateString('en-US', { month: 'short', day: 'numeric', timeZone: 'UTC' });
  return colors => ({
    tooltip: { trigger: 'axis' },
    legend: {},
    xAxis: axis(colors, { type: 'category', data: nights.map(n => label(n.date)) }),
    yAxis: [
      axis(colors, { type: 'value', name: 'Matches', minInterval: 1 }),
      axis(colors, { type: 'value', name: 'Players', minInterval: 1, splitLine: { show: false } }),
    ],
    series: [
      { name: 'Matches', type: 'bar', barMaxWidth: 18, data: nights.map(n => n.matches), itemStyle: { color: withAlpha(colors.accent, 0.85) } },
      { name: 'Players', type: 'line', yAxisIndex: 1, smooth: 0.3, showSymbol: false, data: nights.map(n => n.players), itemStyle: { color: colors.blueText }, lineStyle: { width: 2.5 } },
    ],
  });
}
