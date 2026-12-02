import { ChangeDetectionStrategy, Component, computed, inject, input, numberAttribute, signal } from '@angular/core';
import { RouterLink } from '@angular/router';
import { BackfilledBannerComponent, DataNoticeComponent } from '@shared/dataNotice/dataNotice.component';
import { combinePhases } from '../seasonPlayerStats/combinePhases';
import {
  CARD_METRICS,
  formatMetricValue,
  type MetricDefinition,
  type RankedStatRow,
  rankSeasonStats,
} from '../seasonPlayerStats/seasonLeaderboard';
import type { StatPhase } from '../seasonPlayerStats/seasonPlayerStats.component';
import { SeasonTabsComponent } from '../seasonTabs/seasonTabs.component';
import { SeasonLeaderboardsStore } from './seasonLeaderboards.store';

export const SEASON_CARD_LIMIT = 15;

export interface SeasonLeaderboardCardRow {
  entry: RankedStatRow;
  valueText: string;
}

export interface SeasonLeaderboardCard {
  metric: MetricDefinition;
  rows: SeasonLeaderboardCardRow[];
}

/** The season's dedicated Leaderboards tab: a single-page card grid of Top-15 leaders across ~15 primary stats. */
@Component({
  selector: 'app-season-leaderboards',
  imports: [
    RouterLink,
    SeasonTabsComponent,
    BackfilledBannerComponent,
    DataNoticeComponent,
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
  readonly stats = this.store.stats;
  readonly statsLoaded = this.store.statsLoaded;
  readonly noStats = this.store.noStats;
  readonly isTournament = computed(() => this.summary()?.format === 'Tournament');
  readonly showCards = computed(() => this.shownSeasonID() > 0 && this.summaryDone() && !this.noStats());

  readonly phase = signal<StatPhase>('all');
  readonly query = signal('');

  readonly phases: { id: StatPhase; title: string }[] = [
    { id: 'all', title: 'All' },
    { id: 'regular', title: 'Regular season' },
    { id: 'playoffs', title: 'Playoffs' },
  ];

  private readonly combined = computed(() => combinePhases(this.stats()));
  private readonly showBall = computed(() => this.stats().some(p => p.punches != null || p.swordKills != null));
  private readonly showGrabs = computed(() => this.stats().some(p =>
    p.grabs != null || p.battingAverage != null || p.scoringAverage != null || p.combinedAverage != null));

  private readonly inPhase = computed(() => {
    const phase = this.isTournament() ? 'all' : this.phase();
    return phase === 'all' ? this.combined() : this.stats().filter(p => p.isPlayoffs === (phase === 'playoffs'));
  });

  readonly cards = computed<SeasonLeaderboardCard[]>(() => {
    const rows = this.inPhase();
    if (rows.length === 0)
      return [];
    const query = this.query().trim().toLowerCase();
    const metrics = CARD_METRICS.filter(m =>
      (!m.requiresBall || this.showBall()) && (!m.requiresGrabs || this.showGrabs()));

    return metrics
      .filter(m => rows.some(r => m.value(r) != null))
      .map(metric => {
        const ranked = rankSeasonStats(rows, metric.id, 'desc');
        const filtered = query
          ? ranked.filter(r => r.row.gamertag.toLowerCase().includes(query) || (r.row.teamName?.toLowerCase().includes(query) ?? false))
          : ranked;
        return {
          metric,
          rows: filtered.slice(0, SEASON_CARD_LIMIT).map(entry => ({
            entry,
            valueText: formatMetricValue(entry, metric.id),
          })),
        };
      });
  });

  readonly hasRateCard = computed(() => this.cards().some(c => c.metric.isRate));

  constructor() {
    this.store.seasonID.use(this.seasonID);
  }

  search(event: Event): void {
    this.query.set((event.target as HTMLInputElement).value);
  }
}
