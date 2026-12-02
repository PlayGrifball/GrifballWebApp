import { DOCUMENT, formatNumber } from '@angular/common';
import { ChangeDetectionStrategy, Component, computed, inject, LOCALE_ID, OnInit, signal, viewChild } from '@angular/core';
import { MatFormFieldModule } from '@angular/material/form-field';
import { MatSelectModule } from '@angular/material/select';
import { RouterLink } from '@angular/router';
import type {
  LeaderboardFilter,
  LeaderboardsDto,
  MetricLeaderDto,
  MetricRankDetail,
  PlayerAllTimeRankDto,
  QuickSearchPlayerDto,
} from '@api/models';
import { leaderboardFormats } from '@shared/seasonFormats';
import type { Board } from './board';
import { ALL_FORMATS, LeaderboardsStore } from './leaderboards.store';
import { PlayerSearchComponent } from './playerSearch/playerSearch.component';
import { PlayerSpotlightComponent } from './playerSpotlight/playerSpotlight.component';
import { SkeletonComponent } from '@shared/skeleton/skeleton.component';

export const ALL_TIME_CARD_LIMIT = 50;

type MetricBoard = Exclude<Board, 'rings' | 'dynasties'>;

const METRICS: {
  id: MetricBoard;
  title: string;
  showPerGame: boolean;
  list: (l: LeaderboardsDto) => MetricLeaderDto[];
  rankOf: (s: PlayerAllTimeRankDto) => MetricRankDetail;
}[] = [
  { id: 'goals', title: 'Goals', showPerGame: true, list: l => l.goalLeaders, rankOf: s => s.goals },
  { id: 'kills', title: 'Kills', showPerGame: true, list: l => l.killLeaders, rankOf: s => s.kills },
  { id: 'games', title: 'Games played', showPerGame: false, list: l => l.gamesPlayedLeaders, rankOf: s => s.gamesPlayed },
  { id: 'stops', title: 'Carrier stops', showPerGame: true, list: l => l.carrierStopLeaders, rankOf: s => s.carrierStops },
];

export interface FormattedMetricLeader extends MetricLeaderDto {
  perGameText: string;
}

export interface MetricCardModel {
  id: MetricBoard;
  title: string;
  showPerGame: boolean;
  leaders: FormattedMetricLeader[];
  spotlightDetail: MetricRankDetail | null;
  spotlightOutsideTop: boolean;
}

/** The all-time leaderboards over every season: a single-page card grid of Top-50 leaders across all 6 boards. */
@Component({
  selector: 'app-leaderboards',
  imports: [MatFormFieldModule, MatSelectModule, RouterLink, PlayerSearchComponent, PlayerSpotlightComponent, SkeletonComponent],
  templateUrl: './leaderboards.component.html',
  styleUrl: './leaderboards.component.scss',
  changeDetection: ChangeDetectionStrategy.OnPush,
  providers: [LeaderboardsStore],
})
export class LeaderboardsComponent implements OnInit {
  private readonly store = inject(LeaderboardsStore);
  private readonly locale = inject(LOCALE_ID);
  private readonly document = inject(DOCUMENT);

  readonly boards = this.store.boards;
  readonly loaded = this.store.loaded;
  readonly board = signal<Board>('rings');
  readonly formatOptions = leaderboardFormats;
  /** The formats every board counts, titles and stats alike: any of them, all of them to start with. */
  readonly formats = this.store.formats;
  /** The select's text: "All formats", or the formats chosen ("League season, Late League"). */
  readonly formatsLabel = computed(() => {
    const chosen = this.formats();
    return chosen.length === ALL_FORMATS.length ? 'All formats' : leaderboardFormats.filter(f => chosen.includes(f.value)).map(f => f.label).join(', ');
  });

  /** The text in the player search. */
  readonly searchQuery = signal('');
  readonly spotlight = this.store.spotlight;
  readonly spotlightLoading = this.store.spotlightLoading;
  readonly spotlightError = this.store.spotlightError;

  private readonly search = viewChild.required(PlayerSearchComponent);

  readonly ringLeaders = computed(() => (this.boards()?.ringLeaders ?? []).slice(0, ALL_TIME_CARD_LIMIT));
  readonly dynasties = computed(() => (this.boards()?.dynasties ?? []).slice(0, ALL_TIME_CARD_LIMIT));
  readonly ringsSpotlightOutsideTop = computed(() => {
    const s = this.spotlight();
    return !!s && !this.ringLeaders().some(r => r.userID === s.userID);
  });

  readonly metricCards = computed<MetricCardModel[]>(() => {
    const boards = this.boards();
    if (!boards)
      return [];
    const s = this.spotlight();
    return METRICS.map(m => {
      const leaders = m.list(boards).slice(0, ALL_TIME_CARD_LIMIT).map(leader => ({
        ...leader,
        perGameText: leader.perGame == null ? '-' : formatNumber(leader.perGame, this.locale, '1.2-2'),
      }));
      const spotlightDetail = s ? m.rankOf(s) : null;
      return {
        id: m.id,
        title: m.title,
        showPerGame: m.showPerGame,
        leaders,
        spotlightDetail,
        spotlightOutsideTop: !!s && !leaders.some(l => l.userID === s.userID),
      };
    });
  });

  ngOnInit(): void {
    this.store.load();
  }

  /** Counts the formats chosen, in the select's order; none chosen counts them all again. */
  setFormats(chosen: LeaderboardFilter[]): void {
    this.store.setFormats(chosen);
  }

  selectPlayer(player: QuickSearchPlayerDto): void {
    this.store.lookUp({ query: player.name, userId: player.userID });
  }

  findPlayer(query: string): void {
    this.store.lookUp({ query, userId: null });
  }

  /** Closes the standing, and empties the search, dropping its pending suggestions too. */
  clearSpotlight(): void {
    this.search().reset();
    this.store.lookUp(null);
  }

  focusBoard(board: Board): void {
    this.board.set(board);
    const el = this.document.getElementById(`alltime-${board}`);
    el?.scrollIntoView({ behavior: 'smooth', block: 'nearest' });
  }
}
