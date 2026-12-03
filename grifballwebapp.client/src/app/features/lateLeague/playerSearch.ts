import { isPlatformBrowser } from '@angular/common';
import { inject, PLATFORM_ID, signal } from '@angular/core';
import type { QuickSearchPlayerDto } from '@api/models';
import { SearchService } from '@api/services/search.service';
import { catchError, map, of, Subject, switchMap } from 'rxjs';

/** The fewest characters a player search is made for. */
export const MIN_SEARCH = 2;
/** The most players a search offers. */
export const MAX_CANDIDATES = 5;

/**
 * Finding a player by name for a staff panel to pick: each new term cancels the search before it, so only the latest one's
 * players are offered. Call it in an injection context (a store's field or constructor); it searches in the browser only.
 */
export function playerSearch() {
  const search = inject(SearchService);
  const browser = isPlatformBrowser(inject(PLATFORM_ID));
  const found = signal<QuickSearchPlayerDto[]>([]);
  const terms = new Subject<string>();
  if (browser) {
    terms.pipe(
      switchMap(term => term.length < MIN_SEARCH ? of([]) : search.quickSearch({ q: term }).pipe(
        map(result => result.players),
        catchError(() => of([])),
      )),
    ).subscribe(players => found.set(players.slice(0, MAX_CANDIDATES)));
  }
  return {
    /** The players the last search found, to pick from. */
    candidates: found.asReadonly(),
    /** Looks for players by name. */
    find: (term: string) => terms.next(term.trim()),
    /** Clears what the last search found. */
    clear: () => terms.next(''),
  };
}
