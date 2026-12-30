import { inject, Injectable, signal } from '@angular/core';
import { rxResource } from '@angular/core/rxjs-interop';
import type { RosterLeave } from '@api/models';
import { RosterService } from '@api/services/roster.service';
import { SearchService } from '@api/services/search.service';
import { TeamsService } from '@api/services/teams.service';
import { errorText } from '@shared/errorText';
import { resourceView } from '@shared/resourceView';
import { StoreInput } from '@shared/storeInput';
import { map, Observable, switchMap, timer } from 'rxjs';

/** A player who can be added to a team. */
export interface PlayerChoice {
  userID: number,
  name: string,
}

/** How long typing rests before a search. */
export const SEARCH_WAIT_MS = 300;

/** Changing a team's roster, and the players there are to add. One per dialog (the component provides it). */
@Injectable()
export class ChangeRosterDialogStore {
  private readonly rosters = inject(RosterService);
  private readonly drafts = inject(TeamsService);
  private readonly search = inject(SearchService);

  readonly seasonID = new StoreInput<number>();
  /** The gamertag typed to find any player; empty: the season's signups on no team. */
  readonly query = new StoreInput<string>();

  private readonly signups = resourceView(rxResource({
    params: () => this.seasonID.value(),
    stream: ({ params: seasonID }) => this.drafts.getPlayerPool({ seasonID }).pipe(
      map(players => players.map(p => ({ userID: p.personID, name: p.name })).sort((a, b) => a.name.localeCompare(b.name)))),
  }), [] as PlayerChoice[]);
  /** The season's signups on no team. */
  readonly withoutATeam = this.signups.value;
  /** The list of signups on no team has arrived: until then nobody can be said not to have signed up. */
  readonly signupsKnown = this.signups.resolved;

  private readonly found = resourceView(rxResource({
    params: () => this.query.value() || undefined,
    stream: ({ params: q }) => timer(SEARCH_WAIT_MS).pipe(
      switchMap(() => this.search.quickSearch({ q })),
      map(results => results.players.map(p => ({ userID: p.userID, name: p.name })))),
  }), [] as PlayerChoice[]);
  /** The players the search found. */
  readonly matches = this.found.value;
  readonly searching = this.found.isLoading;

  private readonly _saving = signal(false);
  readonly saving = this._saving.asReadonly();
  /** Why the server refused; the dialog stays open to try again. */
  private readonly _error = signal<string | null>(null);
  readonly error = this._error.asReadonly();

  /** `joinedAt`: when they joined, in UTC; null for now. */
  add(teamID: number, userID: number, joinedAt: string | null, done: () => void): void {
    this.send(this.rosters.addRosterPlayer({ teamID, body: { userID, joinedAt } }), done);
  }

  /** `leftAt`: when they left, in UTC; null for now. */
  remove(teamID: number, userID: number, reason: RosterLeave, leftAt: string | null, done: () => void): void {
    this.send(this.rosters.removeRosterPlayer({ teamID, body: { userID, reason, leftAt } }), done);
  }

  changeCaptain(teamID: number, userID: number, done: () => void): void {
    this.send(this.rosters.changeTeamCaptain({ teamID, body: { userID } }), done);
  }

  private send(request: Observable<void>, done: () => void): void {
    this._saving.set(true);
    this._error.set(null);
    request.subscribe({
      next: () => {
        this._saving.set(false);
        done();
      },
      error: error => {
        this._error.set(errorText(error, 'The roster could not be changed. Try again.'));
        this._saving.set(false);
      },
    });
  }
}
