import { ChangeDetectionStrategy, Component, computed, inject, input, linkedSignal, numberAttribute } from '@angular/core';
import { RouterLink } from '@angular/router';
import type { SeasonSummaryDto } from '@api/models';
import { BackfilledBannerComponent, DataNoticeComponent } from '@shared/dataNotice/dataNotice.component';
import { describePage, PageDescription } from '@shared/pageMeta';
import { SkeletonComponent } from '@shared/skeleton/skeleton.component';
import { combineByUser } from '../seasonPlayerStats/combinePhases';
import {
  CARD_METRICS,
  formatMetricValue,
  hasBallStats,
  hasGrabStats,
  matchesStatQuery,
  type MetricDefinition,
  type RankedStatRow,
  rankSeasonStats,
  STAT_PHASES,
  type StatPhase,
} from '../seasonPlayerStats/seasonLeaderboard';
import { SeasonTabsComponent } from '../seasonTabs/seasonTabs.component';
import { SeasonChartsComponent } from '../seasonCharts/seasonCharts.component';
import { SeasonLeaderboardsStore } from './seasonLeaderboards.store';

export const SEASON_CARD_LIMIT = 15;

export interface LeaderboardTeamRef {
  teamID: number | null;
  teamName: string | null;
}

export interface SeasonLeaderboardCardRow {
  entry: RankedStatRow;
  teams: LeaderboardTeamRef[];
  valueText: string;
}

export interface SeasonLeaderboardCard {
  metric: MetricDefinition;
  rows: SeasonLeaderboardCardRow[];
}

/** A season's leaderboards page metadata for search engines and link previews. */
export function describeSeasonLeaderboards(summary: SeasonSummaryDto): PageDescription {
  const season = summary.division ? `${summary.seasonName} – ${summary.division}` : summary.seasonName;
  return {
    title: `${season} · Leaderboards`,
    description: `Top players and stat leaders for ${season} (${summary.leagueName}).`,
    path: `/season/${summary.seasonID}/leaderboards`,
  };
}

/** The season's dedicated Leaderboards tab: a single-page card grid of Top-15 leaders across ~15 primary stats. */
@Component({
  selector: 'app-season-leaderboards',
  imports: [
    RouterLink,
    SeasonTabsComponent,
    BackfilledBannerComponent,
    DataNoticeComponent,
    SkeletonComponent,
    SeasonChartsComponent,
  ],
  templateUrl: './seasonLeaderboards.component.html',
  styleUrl: './seasonLeaderboards.component.scss',
  changeDetection: ChangeDetectionStrategy.OnPush,
  providers: [SeasonLeaderboardsStore],
})
export class SeasonLeaderboardsComponent {
  private readonly store = inject(SeasonLeaderboardsStore);

  /** The :seasonID of the route (0: the current season). */
  readonly seasonID = input.required({ transform: (value: unknown) => numberAttribute(value, 0) });

  readonly shownSeasonID = this.store.shownSeasonID;
  readonly summary = this.store.summary;
  readonly summaryDone = this.store.summaryDone;
  readonly summaryFailed = this.store.summaryFailed;
  readonly stats = this.store.stats;
  readonly statsLoaded = this.store.statsLoaded;
  readonly statsFailed = this.store.statsFailed;
  readonly noStats = this.store.noStats;
  readonly isTournament = computed(() => this.summary()?.format === 'Tournament');
  readonly loadFailed = computed(() => this.statsFailed() || (this.summaryFailed() && this.shownSeasonID() === 0));
  readonly loading = computed(() => !this.noStats() && !this.loadFailed() && (!this.summaryDone() || !this.statsLoaded()));
  readonly showCards = computed(() => this.shownSeasonID() > 0 && this.summaryDone() && this.statsLoaded() && !this.noStats() && !this.loadFailed());

  readonly phase = linkedSignal<number, StatPhase>({
    source: this.seasonID,
    computation: () => 'all',
  });
  readonly query = linkedSignal<number, string>({
    source: this.seasonID,
    computation: () => '',
  });

  readonly phases = STAT_PHASES;

  private readonly showBall = computed(() => hasBallStats(this.stats()));
  private readonly showGrabs = computed(() => hasGrabStats(this.stats()));

  private readonly activePhase = computed<StatPhase>(() => this.isTournament() ? 'all' : this.phase());

  /** The phase's lines as they are, a line per player and team. */
  readonly phaseRows = computed(() => {
    const phase = this.activePhase();
    const all = this.stats();
    return phase === 'all' ? all : all.filter(p => p.isPlayoffs === (phase === 'playoffs'));
  });

  private readonly teamsByUser = computed(() => {
    const map = new Map<number, LeaderboardTeamRef[]>();
    for (const row of this.phaseRows()) {
      const list = map.get(row.userID) ?? [];
      if (!list.some(t => t.teamID === row.teamID))
        list.push({ teamID: row.teamID, teamName: row.teamName });
      map.set(row.userID, list);
    }
    return map;
  });

  /** The phase's stats, a row per player. */
  readonly inPhase = computed(() => combineByUser(this.phaseRows()));

  /** The stats the season has: the cards' metrics a player has a value of. */
  readonly metrics = computed<MetricDefinition[]>(() => {
    const rows = this.inPhase();
    return CARD_METRICS
      .filter(m => (!m.requiresBall || this.showBall()) && (!m.requiresGrabs || this.showGrabs()))
      .filter(m => rows.some(r => {
        const v = m.value(r);
        return v != null && v !== 0;
      }));
  });

  readonly activePhaseQueryParam = computed<StatPhase | undefined>(() => {
    const p = this.activePhase();
    return p !== 'all' ? p : undefined;
  });

  readonly cards = computed<SeasonLeaderboardCard[]>(() => {
    const rows = this.inPhase();
    if (rows.length === 0)
      return [];
    const query = this.query().trim().toLowerCase();
    const teamsByUser = this.teamsByUser();

    return this.metrics()
      .map(metric => {
        // Players with no value of the stat are left out (they did not record it); under 5 GP on a rate stat stays, unranked
        const ranked = rankSeasonStats(rows, metric.id, 'desc').filter(r => metric.value(r.row) != null);
        const filtered = query
          ? ranked.filter(r => matchesStatQuery(r.row, query)
              || (teamsByUser.get(r.row.userID)?.some(t => t.teamName?.toLowerCase().includes(query)) ?? false))
          : ranked;
        return {
          metric,
          rows: filtered.slice(0, SEASON_CARD_LIMIT).map(entry => ({
            entry,
            teams: teamsByUser.get(entry.row.userID) ?? [{ teamID: entry.row.teamID, teamName: entry.row.teamName }],
            valueText: formatMetricValue(entry, metric.id),
          })),
        };
      });
  });

  readonly hasRateCard = computed(() => this.cards().some(c => c.metric.isRate));

  constructor() {
    this.store.seasonID.use(this.seasonID);
    describePage(() => {
      const summary = this.summary();
      return summary ? describeSeasonLeaderboards(summary) : null;
    });
  }

  search(event: Event): void {
    this.query.set((event.target as HTMLInputElement).value);
  }
}
