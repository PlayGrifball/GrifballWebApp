import { ChangeDetectionStrategy, Component, computed, inject, input, linkedSignal } from '@angular/core';
import { MatFormFieldModule } from '@angular/material/form-field';
import { MatSelectModule } from '@angular/material/select';
import { RouterLink } from '@angular/router';
import { SkeletonComponent } from '@shared/skeleton/skeleton.component';
import { SeasonPlayerStatsStore } from './seasonPlayerStats.store';
import { combineByUser, combinePhases } from './combinePhases';
import {
  COLUMN_PRESETS,
  type ColumnPreset,
  filterStatsByPhase,
  formatMetricValue,
  hasBallStats,
  hasGrabStats,
  kdRatioOf,
  kdSpreadOf,
  type LeaderboardColumnId,
  type LeaderboardMetric,
  matchesStatQuery,
  METRICS,
  METRIC_MAP,
  MIN_RATE_GAMES,
  PREVIEW_COLUMNS,
  rateGamesOf,
  type RankedStatRow,
  rankSeasonStats,
  type SortDirection,
  STAT_PHASES,
  type StatPhase,
  subLabelOf,
  teamStintsByUser,
  winPercentOf,
} from './seasonLeaderboard';

export type { StatPhase } from './seasonLeaderboard';
/** The columns the basic stats table sorts by. */
export type StatSortColumn = 'goals' | 'kills' | 'gamesPlayed';

interface TableColumn {
  id: LeaderboardColumnId;
  label: string;
  metric: LeaderboardMetric;
  basicSort?: StatSortColumn;
  value: (entry: RankedStatRow) => string;
}

const TABLE_COLUMNS: TableColumn[] = [
  { id: 'gamesPlayed', label: 'GP', metric: 'gamesPlayed', basicSort: 'gamesPlayed', value: e => String(e.row.gamesPlayed) },
  { id: 'record', label: 'W-L', metric: 'wins', value: e => `${e.row.wins}-${e.row.losses}` },
  { id: 'winPercent', label: 'Win %', metric: 'winPercent', value: e => formatMetricValue(e, 'winPercent') },
  { id: 'goals', label: 'Goals', metric: 'goals', basicSort: 'goals', value: e => String(e.row.goals) },
  { id: 'goalsPerGame', label: 'Goals/G', metric: 'goalsPerGame', value: e => formatMetricValue(e, 'goalsPerGame') },
  { id: 'kills', label: 'K', metric: 'kills', basicSort: 'kills', value: e => String(e.row.kills) },
  { id: 'killsPerGame', label: 'Kills/G', metric: 'killsPerGame', value: e => formatMetricValue(e, 'killsPerGame') },
  { id: 'deaths', label: 'D', metric: 'deaths', value: e => String(e.row.deaths) },
  { id: 'assists', label: 'A', metric: 'assists', value: e => String(e.row.assists) },
  { id: 'assistsPerGame', label: 'A/G', metric: 'assistsPerGame', value: e => formatMetricValue(e, 'assistsPerGame') },
  { id: 'kdRatio', label: 'K/D', metric: 'kdRatio', value: e => formatMetricValue(e, 'kdRatio') },
  { id: 'kdSpread', label: '+/-', metric: 'kdSpread', value: e => formatMetricValue(e, 'kdSpread') },
  { id: 'carrierKills', label: 'Stops', metric: 'carrierKills', value: e => formatMetricValue(e, 'carrierKills') },
  { id: 'stopsPerGame', label: 'Stops/G', metric: 'stopsPerGame', value: e => formatMetricValue(e, 'stopsPerGame') },
  { id: 'sprees', label: 'Sprees', metric: 'sprees', value: e => String(e.row.sprees) },
  { id: 'multiKills', label: 'Multi', metric: 'multiKills', value: e => String(e.row.multiKills) },
  { id: 'exterminations', label: 'Exterms', metric: 'exterminations', value: e => String(e.row.exterminations) },
  { id: 'punches', label: 'Punches', metric: 'punches', value: e => formatMetricValue(e, 'punches') },
  { id: 'swordKills', label: 'Sword', metric: 'swordKills', value: e => formatMetricValue(e, 'swordKills') },
  { id: 'grabs', label: 'Grabs', metric: 'grabs', value: e => formatMetricValue(e, 'grabs') },
  { id: 'battingAverage', label: 'Bat Avg', metric: 'battingAverage', value: e => formatMetricValue(e, 'battingAverage') },
  { id: 'scoringAverage', label: 'Score Avg', metric: 'scoringAverage', value: e => formatMetricValue(e, 'scoringAverage') },
  { id: 'combinedAverage', label: 'Comb Avg', metric: 'combinedAverage', value: e => formatMetricValue(e, 'combinedAverage') },
];

const SORTED: Record<SortDirection, { ariaSort: string, arrow: string }> = {
  asc: { ariaSort: 'ascending', arrow: '\u25B2' },
  desc: { ariaSort: 'descending', arrow: '\u25BC' },
};
const UNSORTED = { ariaSort: 'none', arrow: '' };

/**
 * The season's player stats, one team's stats, the Overview top-N preview, or the full Season Leaderboards table.
 * Under `All`, regular season and playoffs are combined per team stint while keeping separate team/sub stints distinct.
 * The ranked table (`leaderboard`) has a row per player instead, over all their teams, as the leaderboard cards have.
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
  /** Optional initial phase to show (e.g. from ?phase= query param). */
  readonly initialPhase = input<StatPhase | null>(null);
  /** Hides the Regular season / Playoffs toggle (e.g. for single-bracket tournaments). */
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
  readonly showBall = computed(() => hasBallStats(this.stats()));
  /** Grabs and grifball.com averages, for Halo 3 seasons whose source records them: no empty columns otherwise. */
  readonly showGrabs = computed(() => hasGrabStats(this.stats()));

  readonly showRank = computed(() => this.leaderboard());
  readonly showPhaseButtons = computed(() => !this.hidePhases());

  readonly phase = linkedSignal<StatPhase>(() => {
    this.seasonID();
    this.teamID();
    return this.initialPhase() ?? 'all';
  });
  /** Effective phase: tournaments have no phase split, so always 'all'. */
  private readonly activePhase = computed<StatPhase>(() => this.hidePhases() ? 'all' : this.phase());
  /** The phase column, for one phase's rows: All adds the phases together. */
  readonly showPhase = computed(() => this.activePhase() !== 'all');
  /** Once per load: a keystroke in the filter does not regroup the rows. */
  private readonly combined = computed(() => combinePhases(this.stats()));
  readonly query = linkedSignal(() => {
    this.seasonID();
    this.teamID();
    return '';
  });

  /** Basic/team sort state (null: the server/combined order). */
  readonly sort = linkedSignal<{ column: StatSortColumn, direction: SortDirection } | null>(() => {
    this.seasonID();
    this.teamID();
    return null;
  });
  /** Leaderboard mode sort & preset state. */
  readonly selectedMetric = linkedSignal<LeaderboardMetric>(() => {
    this.seasonID();
    this.teamID();
    return this.initialMetric() ?? 'goals';
  });
  readonly sortDirection = linkedSignal<SortDirection>(() => {
    this.seasonID();
    this.teamID();
    this.initialMetric();
    return 'desc';
  });
  readonly selectedPreset = linkedSignal<ColumnPreset>(() => {
    this.seasonID();
    this.teamID();
    return 'all';
  });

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

  readonly visibleTableColumns = computed(() => {
    const visible = this.visibleColumns();
    return TABLE_COLUMNS.filter(c => visible.has(c.id));
  });

  readonly phases = STAT_PHASES;

  /**
   * The phase's rows. The ranked table (what a card's Full table opens) puts a traded or subbed player's teams together,
   * a row per player, as the cards do, so a player ranks the same on both; otherwise a row per team stint.
   */
  private readonly phaseRows = computed(() => filterStatsByPhase(this.stats(), this.stats(), this.activePhase()));
  private readonly inPhase = computed(() => this.leaderboard()
    ? combineByUser(this.phaseRows())
    : filterStatsByPhase(this.stats(), this.combined(), this.activePhase()));

  /** A ranked row's teams in the phase, each with its own notes (the row puts them together). */
  readonly stintsByUser = computed(() => teamStintsByUser(this.phaseRows()));

  readonly rankedRows = computed<RankedStatRow[]>(() => {
    const inPhase = this.inPhase();
    const query = this.query().trim().toLowerCase();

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

    const stints = this.leaderboard() ? this.stintsByUser() : null;
    // A ranked row is a player over all their teams: any of them matches
    return query
      ? ordered.filter(r => matchesStatQuery(r.row, query)
        || (stints?.get(r.row.userID)?.some(t => t.teamName?.toLowerCase().includes(query)) ?? false))
      : ordered;
  });

  readonly hasUnrankedRateRows = computed(() =>
    this.leaderboard() && this.activeMetricDef().isRate && this.rankedRows().some(r => rateGamesOf(this.activeMetricDef(), r.row) < MIN_RATE_GAMES));

  /** The rows currently displayed (kept as SeasonPlayerStatDto[] for existing callers/tests). */
  readonly shown = computed(() => this.rankedRows().map(r => r.row));

  /** Each basic sortable header's aria-sort and arrow. */
  readonly headers = computed(() => {
    const sort = this.sort();
    const header = (column: StatSortColumn) => sort?.column === column ? SORTED[sort.direction] : UNSORTED;
    return { goals: header('goals'), kills: header('kills'), gamesPlayed: header('gamesPlayed') };
  });

  constructor() {
    this.store.seasonID.use(this.seasonID);
    this.store.teamID.use(this.teamID);
  }

  colMetric(col: TableColumn): LeaderboardMetric {
    return col.id === 'record' && this.isRankedMetric('losses') ? 'losses' : col.metric;
  }

  colActive(col: TableColumn): boolean {
    return col.id === 'record'
      ? this.isRankedMetric('wins') || this.isRankedMetric('losses')
      : this.isRankedMetric(col.metric);
  }

  colSortable(col: TableColumn): boolean {
    return this.leaderboard() || col.basicSort != null;
  }

  colSortHeader(col: TableColumn): { ariaSort: string; arrow: string } {
    if (this.leaderboard())
      return this.metricHeader(this.colMetric(col));
    return col.basicSort ? this.headers()[col.basicSort] : UNSORTED;
  }

  colSortLabel(col: TableColumn): string | null {
    if (col.id !== 'record' || !this.leaderboard())
      return null;
    return this.isRankedMetric('losses') ? 'W-L, ranked by Losses' : 'W-L, ranked by Wins';
  }

  onColumnSort(col: TableColumn): void {
    if (this.leaderboard()) {
      this.sortByMetric(this.colMetric(col));
    } else if (col.basicSort) {
      this.sortBy(col.basicSort);
    }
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
      this.selectedMetric.set(metric);
      this.sortDirection.update(d => d === 'desc' ? 'asc' : 'desc');
    } else {
      this.selectedMetric.set(metric);
      this.sortDirection.set('desc');
    }
  }

  search(event: Event): void {
    this.query.set((event.target as HTMLInputElement).value);
  }
}
