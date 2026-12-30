import { ChangeDetectionStrategy, Component, computed, effect, inject, input, signal, untracked } from '@angular/core';
import { MatFormFieldModule } from '@angular/material/form-field';
import { ChartComponent } from '@shared/charts/chart.component';
import { describeHistory, leagueHistoryOption, playersByYear } from './leagueHistory';
import { MatInputModule } from '@angular/material/input';
import { MatSelectModule } from '@angular/material/select';
import { ActivatedRoute, Router, RouterLink } from '@angular/router';
import type { SeasonListItemDto } from '@api/models';
import { seasonFormatLabel, seasonFormats } from '@shared/seasonFormats';
import type { SeasonFormat } from '@api/models';
import { SkeletonComponent } from '@shared/skeleton/skeleton.component';
import { SeasonsStore } from './seasons.store';

/** Every season so far, the current ones included, filterable by league, game, format and year. */
@Component({
  selector: 'app-seasons',
  imports: [RouterLink, MatFormFieldModule, MatInputModule, MatSelectModule, SkeletonComponent, ChartComponent],
  templateUrl: './seasons.component.html',
  styleUrl: './seasons.component.scss',
  changeDetection: ChangeDetectionStrategy.OnPush,
  providers: [SeasonsStore],
})
export class SeasonsComponent {
  private readonly store = inject(SeasonsStore);
  private router = inject(Router);
  private route = inject(ActivatedRoute);
  /** The filters a link opens the list with (?league=, ?game=, ?format=, ?year=), e.g. a season's league or game label. */
  readonly league = input<string | undefined>(undefined);
  readonly game = input<string | undefined>(undefined);
  readonly format = input<string | undefined>(undefined);
  readonly year = input<string | undefined>(undefined);

  readonly seasons = this.store.seasons;
  /** The season running now, when it has published rules: the page links to them. */
  readonly currentRulesSeasonID = this.store.currentRulesSeasonID;
  readonly loaded = this.store.loaded;
  /** Nothing to show yet: the list is a skeleton until the first one is in. */
  readonly waiting = computed(() => !this.loaded() && this.seasons().length === 0);
  /** The leagues, games and years there are seasons of (from the unfiltered list); the latest year first. */
  readonly leagues = this.store.leagues;
  readonly games = this.store.games;
  readonly years = this.store.years;
  readonly selectedLeague = signal<number | null>(null);
  readonly selectedGame = signal<number | null>(null);
  readonly selectedFormat = signal<SeasonFormat | null>(null);
  readonly selectedYear = signal<number | null>(null);
  readonly formats = seasonFormats;
  /** A season's format label: tournaments are labeled, a league season is not. */
  readonly formatLabel = (s: SeasonListItemDto) => s.format && s.format !== 'LeagueSeason' ? seasonFormatLabel(s.format) : null;
  readonly query = signal('');

  readonly shown = computed(() => {
    const query = this.query().trim().toLowerCase();
    return query
      // Every team of the season, champions included
      ? this.seasons().filter(s => s.seasonName.toLowerCase().includes(query)
        || s.teamNames.some(t => t.toLowerCase().includes(query)))
      : this.seasons();
  });
  /** The seasons shown, as player-seasons a year by game, for the chart: from two years. */
  private readonly history = computed(() => playersByYear(this.shown().map(s => ({ start: s.start, gameVersionName: s.gameVersionName, players: s.playerCount }))));
  readonly historyChart = computed(() => this.history().years.length >= 2 ? leagueHistoryOption(this.history()) : null);
  readonly historyLabel = computed(() => describeHistory(this.history()));
  readonly empty = computed(() => this.loaded() && this.shown().length === 0);

  private optionsLoaded = false;

  constructor() {
    this.store.loadCurrentRules();
    // Opened, or linked to again, with filters in the URL (a league or game label elsewhere): the list they make. A
    // change made here is in the URL already (filtered) and loaded, so it is not loaded twice.
    effect(() => {
      const league = idParam(this.league());
      const game = idParam(this.game());
      const param = this.format();
      const format = seasonFormats.some(f => f.value === param) ? param as SeasonFormat : null;
      const year = idParam(this.year());
      untracked(() => {
        const first = !this.optionsLoaded;
        this.optionsLoaded = true;
        if (!first && league === this.selectedLeague() && game === this.selectedGame() && format === this.selectedFormat() && year === this.selectedYear())
          return;
        this.selectedLeague.set(league);
        this.selectedGame.set(game);
        this.selectedFormat.set(format);
        this.selectedYear.set(year);
        const unfiltered = league === null && game === null && format === null && year === null;
        // The choices are every league's, game's and year's: from the first list when it is unfiltered
        if (first && !unfiltered)
          this.store.loadOptions();
        this.load(first && unfiltered);
      });
    });
  }

  setLeague(leagueID: number | null): void {
    this.selectedLeague.set(leagueID);
    this.filtered();
  }

  setGame(gameVersionID: number | null): void {
    this.selectedGame.set(gameVersionID);
    this.filtered();
  }

  setFormat(format: SeasonFormat | null): void {
    this.selectedFormat.set(format);
    this.filtered();
  }

  setYear(year: number | null): void {
    this.selectedYear.set(year);
    this.filtered();
  }

  search(event: Event): void {
    this.query.set((event.target as HTMLInputElement).value);
  }

  /** The filters changed: they go in the URL, so the filtered list can be linked to and comes back on Back. */
  private filtered(): void {
    this.router.navigate([], {
      relativeTo: this.route,
      queryParams: { league: this.selectedLeague(), game: this.selectedGame(), format: this.selectedFormat(), year: this.selectedYear() },
      replaceUrl: true,
    });
    this.load(false);
  }

  private load(options: boolean): void {
    this.store.load({ leagueID: this.selectedLeague(), gameVersionID: this.selectedGame(), format: this.selectedFormat(), year: this.selectedYear() }, options);
  }
}

function idParam(value: string | undefined): number | null {
  const id = Number(value);
  return value !== undefined && value !== '' && Number.isInteger(id) ? id : null;
}

