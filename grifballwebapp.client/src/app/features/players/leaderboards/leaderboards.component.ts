import { formatNumber } from '@angular/common';
import { ChangeDetectionStrategy, Component, computed, inject, LOCALE_ID, OnInit, signal, viewChild } from '@angular/core';
import { MatFormFieldModule } from '@angular/material/form-field';
import { MatSelectModule } from '@angular/material/select';
import { RouterLink } from '@angular/router';
import type {
  LeaderboardFilter,
  LeaderboardsDto,
  MetricLeaderDto,
  QuickSearchPlayerDto,
  StatLeaderboardDto,
  StatLeaderRowDto,
} from '@api/models';
import { leaderboardFormats } from '@shared/seasonFormats';
import type { Board } from './board';
import { ALL_FORMATS, LeaderboardsStore } from './leaderboards.store';
import { PlayerSearchComponent } from './playerSearch/playerSearch.component';
import { PlayerSpotlightComponent } from './playerSpotlight/playerSpotlight.component';
import { SkeletonComponent } from '@shared/skeleton/skeleton.component';

type MetricBoard = Exclude<Board, 'rings' | 'dynasties' | 'cards'>;

const METRICS: Record<MetricBoard, { title: string, list: (l: LeaderboardsDto) => MetricLeaderDto[] }> = {
  goals: { title: 'Goals', list: l => l.goalLeaders },
  kills: { title: 'Kills', list: l => l.killLeaders },
  games: { title: 'Games played', list: l => l.gamesPlayedLeaders },
  stops: { title: 'Carrier stops', list: l => l.carrierStopLeaders },
};

const STAT_TO_TABLE: Record<string, Board | undefined> = {
  goals: 'goals',
  kills: 'kills',
  gamesPlayed: 'games',
  carrierKills: 'stops',
};

export interface StatCardModel extends StatLeaderboardDto {
  tableBoard: Board | null;
  filteredLeaders: StatLeaderRowDto[];
}

const isMetric = (board: Board): board is MetricBoard => board in METRICS;

/** The all-time leaderboards over every season: full tables per core board plus a Cards view of all career stats. */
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
  /** Filter text inside the Cards tab. */
  readonly cardsQuery = signal('');
  readonly spotlight = this.store.spotlight;
  readonly spotlightLoading = this.store.spotlightLoading;
  readonly spotlightError = this.store.spotlightError;

  private readonly search = viewChild.required(PlayerSearchComponent);

  readonly tabs: { id: Board, title: string }[] = [
    { id: 'rings', title: 'Championships' },
    { id: 'dynasties', title: 'Dynasties' },
    { id: 'goals', title: 'Goals' },
    { id: 'kills', title: 'Kills' },
    { id: 'games', title: 'Games played' },
    { id: 'stops', title: 'Carrier stops' },
    { id: 'cards', title: 'Cards' },
  ];

  /** The table's accessible name: the chosen board's. */
  readonly tableLabel = computed(() => `${this.tabs.find(t => t.id === this.board())!.title} leaderboard`);

  /** The chosen career-total board, its per-game figures ready to show; null for titles/cards views. */
  readonly metric = computed(() => {
    const board = this.board();
    const boards = this.boards();
    if (!boards || !isMetric(board))
      return null;
    return {
      title: METRICS[board].title,
      showPerGame: board !== 'games',
      leaders: METRICS[board].list(boards).map(leader => ({
        ...leader,
        perGameText: leader.perGame == null ? '-' : formatNumber(leader.perGame, this.locale, '1.2-2'),
      })),
    };
  });

  readonly filteredRingLeaders = computed(() => {
    const leaders = this.boards()?.ringLeaders ?? [];
    const q = this.cardsQuery().trim().toLowerCase();
    return q ? leaders.filter(p => p.gamertag.toLowerCase().includes(q)) : leaders;
  });

  readonly filteredDynasties = computed(() => {
    const dynasties = this.boards()?.dynasties ?? [];
    const q = this.cardsQuery().trim().toLowerCase();
    return q ? dynasties.filter(t => t.teamName.toLowerCase().includes(q)) : dynasties;
  });

  readonly statCards = computed<StatCardModel[]>(() => {
    const statBoards = this.boards()?.statBoards ?? [];
    const q = this.cardsQuery().trim().toLowerCase();
    return statBoards.map(card => ({
      ...card,
      tableBoard: STAT_TO_TABLE[card.id] ?? null,
      filteredLeaders: q ? card.leaders.filter(r => r.gamertag.toLowerCase().includes(q)) : card.leaders,
    }));
  });

  readonly hasRateCard = computed(() => this.statCards().some(c => c.isRate));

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

  searchCards(event: Event): void {
    this.cardsQuery.set((event.target as HTMLInputElement).value);
  }
}
