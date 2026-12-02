import { isPlatformBrowser } from '@angular/common';
import { HttpErrorResponse } from '@angular/common/http';
import { inject, Injectable, PLATFORM_ID, signal } from '@angular/core';
import type { LowPriorityPlayerDto, QuickSearchPlayerDto } from '@api/models';
import { LateLeagueService } from '@api/services/late-league.service';
import { SearchService } from '@api/services/search.service';
import { liveReload } from '@core/live/liveReload';
import { LiveTopics } from '@core/live/liveTopics';
import { errorText } from '@shared/errorText';
import { catchError, map, of, Subject, switchMap } from 'rxjs';

/** The fewest characters a player search is made for. */
export const MIN_SEARCH = 2;
/** The most players a search offers. */
export const MAX_CANDIDATES = 5;

/**
 * Late League low priority, for the staff: who is on it (loaded again when a user changes, live), finding a player to put
 * on it, and setting their games (0 takes them off it). The API holds the rules; this says what came of each change.
 * One per panel (the component provides it).
 */
@Injectable()
export class LateLeagueLowPriorityStore {
  private readonly api = inject(LateLeagueService);
  private readonly search = inject(SearchService);

  private readonly _players = signal<LowPriorityPlayerDto[] | null>(null);
  readonly players = this._players.asReadonly();
  private readonly _failed = signal(false);
  /** The list could not be loaded. */
  readonly failed = this._failed.asReadonly();
  private readonly _busy = signal(false);
  /** A change is under way. */
  readonly busy = this._busy.asReadonly();
  private readonly _message = signal<string | null>(null);
  /** What came of the last change. */
  readonly message = this._message.asReadonly();
  private readonly _candidates = signal<QuickSearchPlayerDto[]>([]);
  /** The players the last search found, to pick from. */
  readonly candidates = this._candidates.asReadonly();

  private readonly terms = new Subject<string>();

  constructor() {
    // Staff only, and live: nothing on the server
    if (!isPlatformBrowser(inject(PLATFORM_ID)))
      return;

    // Each new term cancels the search before it: only the latest one's players are offered
    this.terms.pipe(
      switchMap(term => term.length < MIN_SEARCH ? of([]) : this.search.quickSearch({ q: term }).pipe(
        // Only those who can queue: an archive player with no Xbox account can't be put on it
        map(found => found.players.filter(p => p.kind === 'Xbox')),
        catchError(() => of([])),
      )),
    ).subscribe(players => this._candidates.set(players.slice(0, MAX_CANDIDATES)));

    // A user changed (low priority is the user's): the list again
    liveReload(() => [LiveTopics.staffUsers], () => this.load());
    this.load();
  }

  load(): void {
    this.api.getLowPriorityPlayers().subscribe({
      next: players => {
        this._players.set(players);
        this._failed.set(false);
      },
      error: () => this._failed.set(this.players() === null),
    });
  }

  /** Looks for players by name, for the staff to pick one. */
  find(term: string): void {
    this.terms.next(term.trim());
  }

  /** Clears what the last search found. */
  clearCandidates(): void {
    this.terms.next('');
  }

  /** The player on low priority for <games> games, or off it (0), then the list again; <saved> once it is. */
  set(userID: number, name: string, games: number, saved?: () => void): void {
    this._busy.set(true);
    this._message.set(null);
    this.api.setLowPriority({ userID, body: { games } }).subscribe({
      next: result => {
        this._message.set(said(name, result.gamesLeft, result.mmrForfeited));
        this._busy.set(false);
        saved?.();
        this.load();
      },
      error: (err: HttpErrorResponse) => {
        this._message.set(errorText(err, 'Something went wrong, try again'));
        this._busy.set(false);
      },
    });
  }
}

/** What the staff are told a change did. */
export function said(name: string, games: number, mmrForfeited: number): string {
  if (games === 0)
    return `${name} is off low priority.`;
  const left = games === 1 ? '1 game' : `${games} games`;
  return mmrForfeited > 0
    ? `${name} is on low priority for ${left}. The game forfeited going on it cost ${mmrForfeited} MMR.`
    : `${name} is on low priority for ${left}.`;
}
