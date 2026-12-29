import { HttpErrorResponse } from '@angular/common/http';
import { inject, Injectable, signal } from '@angular/core';
import { rxResource } from '@angular/core/rxjs-interop';
import { MatSnackBar } from '@angular/material/snack-bar';
import type { QuickSearchPlayerDto, SeasonAwardRequestDto, SeasonAwardsChangedDto } from '@api/models';
import { SearchService } from '@api/services/search.service';
import { SeasonAwardsService } from '@api/services/season-awards.service';
import { SeasonService } from '@api/services/season.service';
import { liveReload } from '@core/live/liveReload';
import { LiveTopics } from '@core/live/liveTopics';
import { errorText } from '@shared/errorText';
import { resourceView } from '@shared/resourceView';
import { StoreInput } from '@shared/storeInput';
import { catchError, map, Observable, of } from 'rxjs';

/** The fewest characters a player search is made for. */
export const MIN_SEARCH = 2;
/** The most players a search offers. */
export const MAX_CANDIDATES = 5;

/**
 * A season's awards for staff (#885): the archive's and the ones staff gave, drafts too, what the season's leaders could be
 * given, and the season's teams to name as winners. Loaded again when any season's awards change (live). Every change says how
 * it went in a snackbar; the API holds the rules. One per page (the component provides it).
 */
@Injectable()
export class SeasonAwardsEditStore {
  private readonly api = inject(SeasonAwardsService);
  private readonly seasons = inject(SeasonService);
  private readonly search = inject(SearchService);
  private readonly snackbar = inject(MatSnackBar);

  /** The season: the component's input. */
  readonly seasonID = new StoreInput<number>();

  private readonly awardsLoad = resourceView(rxResource({
    params: () => this.seasonID.value(),
    stream: ({ params: seasonID }) => this.api.getStaffSeasonAwards({ seasonID }),
  }), []);
  /** The season's awards as staff see them: the archive's first, then the ones staff gave in their order. */
  readonly awards = this.awardsLoad.value;
  /** The awards are on their way: a skeleton. */
  readonly firstLoad = this.awardsLoad.firstLoad;
  /** They could not be read. */
  readonly failed = this.awardsLoad.failed;

  private readonly suggestionsLoad = resourceView(rxResource({
    params: () => this.seasonID.value(),
    stream: ({ params: seasonID }) => this.api.getSuggestedSeasonAwards({ seasonID }).pipe(catchError(() => of([]))),
  }), []);
  /** What the season's leaders could be given, under the names past seasons used. */
  readonly suggestions = this.suggestionsLoad.value;

  private readonly teamsLoad = resourceView(rxResource({
    params: () => this.seasonID.value(),
    stream: ({ params: seasonID }) => this.seasons.getSeasonTeams({ seasonID }).pipe(catchError(() => of([]))),
  }), []);
  /** The season's teams, to name as winners. */
  readonly teams = this.teamsLoad.value;

  private readonly _busy = signal(false);
  /** A change is under way. */
  readonly busy = this._busy.asReadonly();

  private readonly _candidates = signal<QuickSearchPlayerDto[]>([]);
  /** The players the last search found, to pick from. */
  readonly candidates = this._candidates.asReadonly();

  constructor() {
    // Any season's awards changed: read again, in place
    liveReload(() => this.seasonID.value() ? [LiveTopics.staffAwards] : [], () => {
      this.awardsLoad.reload();
      this.suggestionsLoad.reload();
    });
  }

  /** Looks for players by name to pick a winner from; none for a short term. */
  find(term: string): void {
    const text = term.trim();
    if (text.length < MIN_SEARCH) {
      this._candidates.set([]);
      return;
    }
    this.search.quickSearch({ q: text }).pipe(
      // Only those with an Xbox account have a name to list them by
      map(found => found.players.filter(p => p.kind === 'Xbox')),
      catchError(() => of([] as QuickSearchPlayerDto[])),
    ).subscribe(players => this._candidates.set(players.slice(0, MAX_CANDIDATES)));
  }

  clearCandidates(): void {
    this._candidates.set([]);
  }

  /** Gives an award as a draft; <done> once it is. */
  give(request: SeasonAwardRequestDto, done?: () => void): void {
    this.run(this.api.giveSeasonAward({ seasonID: this.seasonID.value()!, body: request }), `Gave ${request.name}, as a draft`, done);
  }

  /** Changes the award named <name> to <request>. */
  change(name: string, request: SeasonAwardRequestDto, done?: () => void): void {
    this.run(this.api.changeSeasonAward({ seasonID: this.seasonID.value()!, name, body: request }), `Changed ${request.name}`, done);
  }

  remove(name: string): void {
    this.run(this.api.removeSeasonAward({ seasonID: this.seasonID.value()!, name }), `Removed ${name}`);
  }

  /** Puts the awards staff gave in this order. */
  arrange(names: string[]): void {
    this.run(this.api.arrangeSeasonAwards({ seasonID: this.seasonID.value()!, body: { names } }), 'Saved the order');
  }

  /** Publishes the drafts named, or every draft when none are named. */
  publish(names: string[]): void {
    this.run(this.api.publishSeasonAwards({ seasonID: this.seasonID.value()!, body: { names } }), 'Published', undefined,
      (result: SeasonAwardsChangedDto) => result.names.length === 0 ? 'No draft was left to publish' : `Published ${result.names.join(', ')}`);
  }

  /** Takes the published awards named, or all of staff's, back to drafts. */
  withdraw(names: string[]): void {
    this.run(this.api.withdrawSeasonAwards({ seasonID: this.seasonID.value()!, body: { names } }), 'Taken back', undefined,
      (result: SeasonAwardsChangedDto) => result.names.length === 0 ? 'No published award was left to take back' : `Back to drafts: ${result.names.join(', ')}`);
  }

  private run<T>(call: Observable<T>, said: string, done?: () => void, saidOf?: (result: T) => string): void {
    this._busy.set(true);
    call.subscribe({
      next: result => {
        this._busy.set(false);
        this.snackbar.open(saidOf ? saidOf(result) : said);
        done?.();
        this.awardsLoad.reload();
        this.suggestionsLoad.reload();
      },
      error: (err: HttpErrorResponse) => {
        this._busy.set(false);
        this.snackbar.open(errorText(err, 'Something went wrong, try again'));
      },
    });
  }
}
