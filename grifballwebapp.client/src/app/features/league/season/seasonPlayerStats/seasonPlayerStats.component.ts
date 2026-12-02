import { ChangeDetectionStrategy, Component, computed, inject, input, linkedSignal, signal } from '@angular/core';
import { MatFormFieldModule } from '@angular/material/form-field';
import { MatSelectModule } from '@angular/material/select';
import { RouterLink } from '@angular/router';
import { SkeletonComponent } from '@shared/skeleton/skeleton.component';
import { SeasonPlayerStatsStore } from './seasonPlayerStats.store';
import { combinePhases } from './combinePhases';
import {
  COLUMN_PRESETS,
  type ColumnPreset,
  kdRatioOf,
  kdSpreadOf,
  type LeaderboardColumnId,
  type LeaderboardMetric,
  METRICS,
  METRIC_MAP,
  MIN_RATE_GAMES,
  PREVIEW_COLUMNS,
  type RankedStatRow,
  rankSeasonStats,
  type SortDirection,
  subLabelOf,
  winPercentOf,
} from './seasonLeaderboard';

export type StatPhase = 'all' | 'regular' | 'playoffs';
/** The columns the basic stats table sorts by. */
export type StatSortColumn = 'goals' | 'kills' | 'gamesPlayed';

const SORTED: Record<SortDirection, { ariaSort: string, arrow: string }> = {
  asc: { ariaSort: 'ascending', arrow: '\u25B2' },
  desc: { ariaSort: 'descending', arrow: '\u25BC' },
};
const UNSORTED = { ariaSort: 'none', arrow: '' };

/**
 * The season's player stats, one team's stats, the Overview top-N preview, or the full Season Leaderboards table.
 * Under `All`, regular season and playoffs are combined per team stint while keeping separate team/sub stints distinct.
 */
@Component({
  selector: 'app-season-player-stats',
  imports: [MatFormFieldModule, MatSelectModule, RouterLink, SkeletonComponent],
  templateUrl: './seasonPlayerStats.component.html',
  styleUrl: './seasonPlayerStats.component.scss',
  changeDetection: ChangeDetectionStrategy.OnPush,
  providers: [SeasonPlayerStatsStore],
})
export class SeasonPlayerStatsComponent {
  private readonly store = inject(SeasonPlayerStatsStore);

  readonly seasonID = input.required<number>();
  /** Only this team's players; null or unset for the whole season. */
  readonly teamID = input<number | null>(null);
  /** Full Season Leaderboards table mode: enables # rank, Rank-by + Columns dropdowns, all stats, per-game rates, and 5 GP rule. */
  readonly leaderboard = input(false);
  /** Optional initial metric to rank by (e.g. from ?rankBy= query param). */
  readonly initialMetric = input<LeaderboardMetric | null>(null);
  /** Hides the Regular season / Playoffs phase toggle (for Tournaments). */
  readonly hidePhases = input(false);

  /** The rows as the server sent them (none while loading, or if they could not be loaded). */
  readonly stats = this.store.stats;
  readonly loaded = this.store.loaded;
  readonly hasRows = computed(() => this.stats().length > 0);
  /** A team without stats (or while they load) shows nothing; the season's table always shows. */
  readonly visible = computed(() => this.teamID() == null || this.hasRows());
  /** The team column, for the season's table: a team's own page does not need it. */
  readonly showTeam = computed(() => this.teamID() == null);
  /** Punches and sword kills, for a season whose games record them (Infinite modes decoded from their score): no empty columns otherwise. */
  readonly showBall = computed(() => this.stats().some(p => p.punches != null || p.swordKills != null));
  /** Grabs and grifball.com averages, for Halo 3 seasons whose source records them: no empty columns otherwise. */
  readonly showGrabs = computed(() => this.stats().some(p => p.grabs != null || p.battingAverage != null || p.scoringAverage != null || p.combinedAverage != null));

  readonly showRank = computed(() => this.leaderboard());
  readonly showPhaseButtons = computed(() => !this.hidePhases());

  readonly phase = signal<StatPhase>('all');
  /** The phase column, for one phase's rows: All adds the phases together. */
  readonly showPhase = computed(() => this.phase() !== 'all');
  /** Once per load: a keystroke in the filter does not regroup the rows. */
  private readonly combined = computed(() => combinePhases(this.stats()));
  readonly query = signal('');

  /** Basic/team sort state (null: the server/combined order). */
  readonly sort = signal<{ column: StatSortColumn, direction: SortDirection } | null>(null);
  /** Leaderboard mode sort & preset state. */
  readonly selectedMetric = linkedSignal<LeaderboardMetric>(() => this.initialMetric() ?? 'goals');
  readonly sortDirection = signal<SortDirection>('desc');
  readonly selectedPreset = signal<ColumnPreset>('all');

  readonly columnPresets = COLUMN_PRESETS;
  readonly availableMetrics = computed(() => METRICS.filter(m =>
    (!m.requiresBall || this.showBall()) && (!m.requiresGrabs || this.showGrabs())));
  readonly activeMetric = computed<LeaderboardMetric>(() => {
    const chosen = this.selectedMetric();
    return this.availableMetrics().some(m => m.id === chosen) ? chosen : 'goals';
  });
  readonly activeMetricDef = computed(() => METRIC_MAP.get(this.activeMetric())!);

  readonly visibleColumns = computed(() => {
    if (!this.leaderboard()) {
      return new Set<LeaderboardColumnId>(
        [...PREVIEW_COLUMNS].filter(c =>
          (c !== 'punches' && c !== 'swordKills' || this.showBall()) &&
          (c !== 'grabs' && c !== 'battingAverage' && c !== 'scoringAverage' && c !== 'combinedAverage' || this.showGrabs())),
      );
    }
    const preset = COLUMN_PRESETS.find(p => p.id === this.selectedPreset()) ?? COLUMN_PRESETS[0];
    const cols = new Set<LeaderboardColumnId>(preset.columns);
    // Always keep the ranked metric's column visible so # matches what's shown
    cols.add(this.activeMetricDef().column);
    if (!this.showBall()) {
      cols.delete('punches');
      cols.delete('swordKills');
    }
    if (!this.showGrabs()) {
      cols.delete('grabs');
      cols.delete('battingAverage');
      cols.delete('scoringAverage');
      cols.delete('combinedAverage');
    }
    return cols;
  });

  readonly phases: { id: StatPhase; title: string }[] = [
    { id: 'all', title: 'All' },
    { id: 'regular', title: 'Regular season' },
    { id: 'playoffs', title: 'Playoffs' },
  ];

  private readonly inPhase = computed(() => {
    const phase = this.hidePhases() ? 'all' : this.phase();
    return phase === 'all' ? this.combined() : this.stats().filter(p => p.isPlayoffs === (phase === 'playoffs'));
  });

  readonly hasUnrankedRateRows = computed(() =>
    this.leaderboard() && this.activeMetricDef().isRate && this.inPhase().some(r => r.gamesPlayed < MIN_RATE_GAMES));

  readonly rankedRows = computed<RankedStatRow[]>(() => {
    const inPhase = this.inPhase();
    const query = this.query().trim().toLowerCase();
    const matchesQuery = (r: RankedStatRow) =>
      !query || r.row.gamertag.toLowerCase().includes(query) || (r.row.teamName?.toLowerCase().includes(query) ?? false);

    let ordered: RankedStatRow[];
    if (this.leaderboard()) {
      ordered = rankSeasonStats(inPhase, this.activeMetric(), this.sortDirection());
    } else {
      const sort = this.sort();
      const base = !sort
        ? inPhase
        : [...inPhase].sort((a, b) => (sort.direction === 'asc' ? 1 : -1) * (a[sort.column] - b[sort.column]));
      ordered = base.map(row => ({
        row,
        rank: null,
        goalsPerGame: null,
        killsPerGame: null,
        assistsPerGame: null,
        stopsPerGame: null,
        winPercent: winPercentOf(row),
        kdRatio: kdRatioOf(row),
        kdSpread: kdSpreadOf(row),
        subLabel: subLabelOf(row),
      }));
    }

    return query ? ordered.filter(matchesQuery) : ordered;
  });

  /** The rows currently displayed (kept as SeasonPlayerStatDto[] for existing callers/tests). */
  readonly shown = computed(() => this.rankedRows().map(r => r.row));

  /** Each basic sortable header's aria-sort and arrow. */
  readonly headers = computed(() => {
    if (this.leaderboard()) {
      const active = this.activeMetric();
      const dir = this.sortDirection();
      const header = (column: LeaderboardMetric) => active === column ? SORTED[dir] : UNSORTED;
      return {
        goals: header('goals'),
        kills: header('kills'),
        gamesPlayed: header('gamesPlayed'),
      };
    }
    const sort = this.sort();
    const header = (column: StatSortColumn) => sort?.column === column ? SORTED[sort.direction] : UNSORTED;
    return { goals: header('goals'), kills: header('kills'), gamesPlayed: header('gamesPlayed') };
  });

  constructor() {
    this.store.seasonID.use(this.seasonID);
    this.store.teamID.use(this.teamID);
  }

  hasCol(col: LeaderboardColumnId): boolean {
    return this.visibleColumns().has(col);
  }

  metricHeader(metric: LeaderboardMetric): { ariaSort: string; arrow: string } {
    return this.leaderboard() && this.activeMetric() === metric ? SORTED[this.sortDirection()] : UNSORTED;
  }

  isRankedMetric(metric: LeaderboardMetric): boolean {
    return this.leaderboard() && this.activeMetric() === metric;
  }

  setMetric(metric: LeaderboardMetric): void {
    this.selectedMetric.set(metric);
    this.sortDirection.set('desc');
  }

  /** Sorts by a basic column (or metric in leaderboard mode), most first; clicking again flips direction. */
  sortBy(column: StatSortColumn): void {
    if (this.leaderboard()) {
      this.sortByMetric(column);
      return;
    }
    this.sort.update(sort => sort?.column === column
      ? { column, direction: sort.direction === 'desc' ? 'asc' : 'desc' }
      : { column, direction: 'desc' });
  }

  sortByMetric(metric: LeaderboardMetric): void {
    if (!this.leaderboard())
      return;
    if (this.activeMetric() === metric) {
      this.sortDirection.update(d => d === 'desc' ? 'asc' : 'desc');
    } else {
      this.selectedMetric.set(metric);
      this.sortDirection.set('desc');
    }
  }

  search(event: Event): void {
    this.query.set((event.target as HTMLInputElement).value);
  }

  formatRate(value: number | null): string {
    return value == null ? '-' : value.toFixed(2);
  }
}
