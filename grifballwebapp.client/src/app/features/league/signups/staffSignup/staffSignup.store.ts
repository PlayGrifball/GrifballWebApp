import { HttpErrorResponse } from '@angular/common/http';
import { computed, inject, Injectable, signal } from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import type { QuickSearchPlayerDto, SignupBodyDto, SignupResponseDto } from '@api/models';
import { LeaderboardsService } from '@api/services/leaderboards.service';
import { SignupsService } from '@api/services/signups.service';
import { QUICK_SEARCH_MIN_LENGTH } from '@core/layout/quickSearch/quickSearch.store';
import { errorText } from '@shared/errorText';
import { catchError, map, of, Subject, switchMap, timer } from 'rxjs';
import { AvailabilityService } from '../../availability.service';
import { emptySignup } from '../../signupForm/signupForm.store';

/** How long typing pauses before the players are searched. */
export const PLAYER_SEARCH_DEBOUNCE_MS = 250;

/** What the signup form edits of a signup. */
export function staffSignupBody(signup: SignupResponseDto): SignupBodyDto {
  return { teamName: signup.teamName, willCaptain: signup.willCaptain, requiresAssistanceDrafting: signup.requiresAssistanceDrafting, timeslots: signup.timeslots ?? [] };
}

/**
 * Staff adding a player's signup or correcting one: the player (found by search when adding), their signup as it is (or an
 * empty one with the season's timeslots), and saving it. One per dialog (the component provides it).
 */
@Injectable()
export class StaffSignupStore {
  private readonly signups = inject(SignupsService);
  private readonly leaderboards = inject(LeaderboardsService);
  private readonly availability = inject(AvailabilityService);

  /** The player the signup is for, once picked (or known). */
  private readonly _player = signal<{ userID: number, name: string } | null>(null);
  readonly player = this._player.asReadonly();
  /** The signup as loaded; empty until the player's arrives. */
  private readonly _signup = signal(emptySignup());
  readonly signup = this._signup.asReadonly();
  /** The signup and its timeslots are in (or failed to load). */
  private readonly _loaded = signal(false);
  readonly loaded = this._loaded.asReadonly();
  private readonly _saving = signal(false);
  readonly saving = this._saving.asReadonly();
  /** Why the server refused the player or the signup; the dialog stays open to try again. */
  private readonly _error = signal<string | null>(null);
  readonly error = this._error.asReadonly();

  /** The players the search found for the text typed, once typing pauses. */
  private readonly _results = signal<QuickSearchPlayerDto[]>([]);
  readonly results = this._results.asReadonly();
  readonly picked = computed(() => this._player() !== null);

  /** Each new text cancels the pending search and any request in flight, so a stale answer never lands after a newer one. */
  private readonly texts = new Subject<string>();

  constructor() {
    this.texts.pipe(
      switchMap(text => text.length < QUICK_SEARCH_MIN_LENGTH ? of([]) : timer(PLAYER_SEARCH_DEBOUNCE_MS).pipe(
        switchMap(() => this.leaderboards.searchPlayers({ query: text })),
        catchError(() => of([])),
        map(results => [...results]),
      )),
      takeUntilDestroyed(),
    ).subscribe(results => this._results.set(results));
  }

  /** Searches the players for the text, once typing pauses. */
  search(text: string): void {
    this.texts.next(text.trim());
  }

  /** Loads the player's signup for the season: theirs, or a blank one with the season's timeslots. */
  /** Set when the player's signup could not be read and the player was kept (correcting one): the dialog offers to try again. */
  readonly loadFailed = signal(false);

  load(seasonID: number, userID: number, name: string, backToSearchOnFailure = true): void {
    this._player.set({ userID, name });
    this._signup.set(emptySignup());
    this._loaded.set(false);
    this._error.set(null);
    this._results.set([]);
    this.signups.getSignupForStaff({ seasonID, userID, offset: this.availability.getDif() }).subscribe({
      next: signup => {
        this._player.set({ userID, name: signup.personName || name });
        this._signup.set(staffSignupBody(signup));
        this._loaded.set(true);
      },
      error: (e: HttpErrorResponse) => {
        this._error.set(errorText(e, 'The player\'s signup could not be loaded.'));
        // Back to the search, so another player can be picked
        this._player.set(null);
        this._loaded.set(true);
      },
    });
  }

  /** Forgets the player picked, to pick another. */
  unpick(): void {
    this._player.set(null);
    this._loaded.set(false);
    this._error.set(null);
  }

  /** Adds the signup (or corrects it, when `adding` is false); `done` runs once the server takes it. */
  save(seasonID: number, adding: boolean, body: SignupBodyDto, done: () => void): void {
    const player = this._player();
    if (player === null)
      return;
    this._saving.set(true);
    this._error.set(null);
    const request = adding
      ? this.signups.addSignupByStaff({ seasonID, userID: player.userID, body })
      : this.signups.changeSignupByStaff({ seasonID, userID: player.userID, body });
    request.subscribe({
      next: () => {
        this._saving.set(false);
        done();
      },
      error: (e: HttpErrorResponse) => {
        this._saving.set(false);
        this._error.set(errorText(e, 'The signup could not be saved.'));
      },
    });
  }
}
