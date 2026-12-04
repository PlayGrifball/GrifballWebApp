import { computed, effect, inject, Injectable, signal, untracked } from '@angular/core';
import type { SeasonLiveDto, SeasonPlayerStatDto, SeasonSummaryDto } from '@api/models';
import { SeasonService } from '@api/services/season.service';
import { liveData } from '@core/live/liveReload';
import { seasonTopics } from '@core/live/liveTopics';
import { StoreInput } from '@shared/storeInput';
import { whileCurrent } from '@shared/whileCurrent';
import { missing, SeasonSummaryService } from '../seasonSummary';

/**
 * A season's leaderboards page state: resolves season 0 to the current season, loads its summary and
 * player stats, and refreshes in place on live season updates.
 */
@Injectable()
export class SeasonLeaderboardsStore {
  private readonly seasons = inject(SeasonService);
  private readonly summaries = inject(SeasonSummaryService);

  /** The route's season (0: the current season): the component's input. */
  readonly seasonID = new StoreInput<number>();

  private readonly _shownSeasonID = signal(0);
  readonly shownSeasonID = this._shownSeasonID.asReadonly();
  private readonly _summary = signal<SeasonSummaryDto | null>(null);
  readonly summary = this._summary.asReadonly();
  private readonly _summaryDone = signal(false);
  readonly summaryDone = this._summaryDone.asReadonly();
  private readonly _summaryFailed = signal(false);
  readonly summaryFailed = this._summaryFailed.asReadonly();
  private readonly _stats = signal<SeasonPlayerStatDto[]>([]);
  readonly stats = this._stats.asReadonly();
  private readonly _statsLoaded = signal(false);
  readonly statsLoaded = this._statsLoaded.asReadonly();
  private readonly _statsFailed = signal(false);
  readonly statsFailed = this._statsFailed.asReadonly();

  /** A backfilled or ended season without any player stats says so instead of empty cards. */
  readonly noStats = computed(() => missing(this.summary(), s => s.playerStatCount));

  constructor() {
    effect(() => {
      const routeSeasonID = this.seasonID.value();
      if (routeSeasonID !== undefined)
        untracked(() => this.show(routeSeasonID));
    });
    liveData<SeasonLiveDto>(
      () => this.shownSeasonID() ? seasonTopics(this.shownSeasonID()) : [],
      page => {
        if (page.seasonID !== this.shownSeasonID())
          return true;
        this._stats.set(page.playerStats);
        this._statsLoaded.set(true);
        this._statsFailed.set(false);
        if (!page.summary)
          return false;
        this._summary.set(page.summary);
        this._summaryDone.set(true);
        this._summaryFailed.set(false);
        return true;
      },
      () => {
        const id = this.shownSeasonID();
        if (id)
          this.load(id);
      },
    );
  }

  private show(routeSeasonID: number): void {
    this._summary.set(null);
    this._summaryDone.set(false);
    this._summaryFailed.set(false);
    this._stats.set([]);
    this._statsLoaded.set(false);
    this._statsFailed.set(false);
    this._shownSeasonID.set(routeSeasonID);
    if (routeSeasonID !== 0) {
      this.load(routeSeasonID);
      return;
    }
    this.seasons.getCurrentSeasonId()
      .pipe(whileCurrent(routeSeasonID, this.seasonID.value))
      .subscribe({
        next: seasonID => {
          this._shownSeasonID.set(seasonID);
          this.load(seasonID);
        },
        error: () => {
          this._summaryDone.set(true);
          this._summaryFailed.set(true);
          this._statsLoaded.set(true);
          this._statsFailed.set(true);
        },
      });
  }

  private load(seasonID: number): void {
    this.summaries.get(seasonID)
      .pipe(whileCurrent(seasonID, this.shownSeasonID))
      .subscribe({
        next: s => {
          this._summary.set(s);
          this._summaryDone.set(true);
          this._summaryFailed.set(false);
        },
        error: () => {
          this._summaryDone.set(true);
          this._summaryFailed.set(true);
        },
      });
    this.seasons.getSeasonPlayerStats({ seasonID })
      .pipe(whileCurrent(seasonID, this.shownSeasonID))
      .subscribe({
        next: rows => {
          this._stats.set(rows);
          this._statsLoaded.set(true);
          this._statsFailed.set(false);
        },
        error: () => {
          this._statsLoaded.set(true);
          this._statsFailed.set(true);
        },
      });
  }
}
