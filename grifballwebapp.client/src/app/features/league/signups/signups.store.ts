import { HttpErrorResponse } from '@angular/common/http';
import { computed, inject, Injectable, linkedSignal } from '@angular/core';
import { rxResource } from '@angular/core/rxjs-interop';
import { SeasonService } from '@api/services/season.service';
import { SignupsService } from '@api/services/signups.service';
import { SeasonHistoryService } from '@api/services/season-history.service';
import { errorText } from '@shared/errorText';
import { resourceView } from '@shared/resourceView';
import { StoreInput } from '@shared/storeInput';
import { tap } from 'rxjs';
import { SeasonSummaryService } from '../season/seasonSummary';
import { AppLog } from '@core/telemetry/appLog';
import { liveReload } from '@core/live/liveReload';
import { LiveTopics } from '@core/live/liveTopics';

/**
 * A season's signups and summary: the route's season, or the current one when it names none (0). A new season drops
 * what was shown, and cancels any request still on its way for the last one. One per page (the component provides it).
 */
@Injectable()
export class SignupsStore {
  private readonly log = inject(AppLog);
  private readonly seasons = inject(SeasonService);
  private readonly signups = inject(SignupsService);
  private readonly summaries = inject(SeasonSummaryService);
  private readonly history = inject(SeasonHistoryService);

  /** The route's season (0: the current season): the component's input. */
  readonly seasonID = new StoreInput<number>();

  /** The current season's ID, asked for only while the route names none. */
  private readonly current = resourceView(rxResource({
    params: () => this.seasonID.value() === 0 ? true : undefined,
    stream: () => this.seasons.getCurrentSeasonId(),
  }), null);
  /** The season shown: the route's, or the current season's ID once known (0 until then). */
  readonly shownSeasonID = computed(() => this.seasonID.value() || this.current.value() || 0);

  private readonly list = resourceView(rxResource({
    params: () => this.shownSeasonID() || undefined,
    stream: ({ params: seasonID }) => this.signups.getSignups({ seasonID })
      .pipe(tap({ error: e => this.log.error('Failed to load the signups', e) })),
  }), []);
  readonly signUps = this.list.value;
  /** The signups are on their way (the current season's ID first, when the route names none): a skeleton. */
  readonly firstLoad = computed(() => this.current.firstLoad() || this.list.firstLoad());
  /** The signups could not be read: the page says so, never "0 signed up". */
  readonly failed = this.list.failed;

  /** The season's summary (a backfilled season says it has no signups); none while it loads, or if it can't be read. */
  private readonly loadedSummary = resourceView(rxResource({
    params: () => this.shownSeasonID() || undefined,
    stream: ({ params: seasonID }) => this.summaries.get(seasonID),
  }), null);
  readonly summary = this.loadedSummary.value;

  /** The league's season before this one with signups, to set this one's against; null when there is none (or until loaded). */
  private readonly previousSignups = resourceView(rxResource({
    params: () => this.shownSeasonID() || undefined,
    stream: ({ params: seasonID }) => this.history.getPreviousSignups({ seasonID }),
  }), null);
  readonly previous = this.previousSignups.value;

  /** Staff only (the page says so: `forStaff`): the list of who can't sign up again is read. */
  readonly forStaff = new StoreInput<boolean>();

  /** Whom staff withdrew from the season and chose they can't sign up again, for staff; empty for anyone else (nothing is asked of the server). */
  private readonly withdrawnList = resourceView(rxResource({
    params: () => this.forStaff.value() && this.shownSeasonID() ? this.shownSeasonID() : undefined,
    stream: ({ params: seasonID }) => this.signups.getWithdrawals({ seasonID })
      .pipe(tap({ error: e => this.log.error('Failed to load who can\'t sign up again', e) })),
  }), []);
  readonly withdrawals = this.withdrawnList.value;

  /** What staff are told of the last change they made: whether the player was sent a message, and why not. Dropped with the season. */
  private readonly _notice = linkedSignal<number, string>({ source: () => this.shownSeasonID(), computation: () => '' });
  readonly notice = this._notice.asReadonly();

  /** Why the server refused the last withdrawal (a player on a team, say); null when there is none to show. */
  private readonly _withdrawError = linkedSignal<number, string | null>({ source: () => this.shownSeasonID(), computation: () => null });
  readonly withdrawError = this._withdrawError.asReadonly();

  /** Forgets the last refusal. */
  clearWithdrawError(): void {
    this._withdrawError.set(null);
  }

  /** Reads the signups again, after staff added or corrected one, with what they were told of the player. */
  reload(notice = ''): void {
    this._notice.set(notice);
    this.list.reload();
    this.withdrawnList.reload();
  }

  /** Staff withdraw the player's signup; the list reads again once the server takes it, and the reason shows when it doesn't. */
  withdraw(userID: number, canSignUpAgain: boolean, reason: string | null): void {
    this._withdrawError.set(null);
    this.signups.withdrawSignupByStaff({ seasonID: this.shownSeasonID(), userID, body: { canSignUpAgain, reason } }).subscribe({
      next: result => this.reload(result.playerNotice),
      error: (e: HttpErrorResponse) => {
        this.log.error('Failed to withdraw the signup', e);
        this._withdrawError.set(errorText(e, 'The signup could not be withdrawn.'));
      },
    });
  }

  /** Staff let the player sign up again without adding a signup; the lists read again, and the refusal shows when the server refuses. */
  allow(userID: number): void {
    this._withdrawError.set(null);
    this.signups.allowSignupByStaff({ seasonID: this.shownSeasonID(), userID }).subscribe({
      next: result => this.reload(result.playerNotice),
      error: (e: HttpErrorResponse) => {
        this.log.error('Failed to allow the player to sign up again', e);
        this._withdrawError.set(errorText(e, 'The player could not be allowed to sign up again.'));
      },
    });
  }

  constructor() {
    // A signup made, changed or withdrawn: the list again, in place
    liveReload(() => this.shownSeasonID() ? [LiveTopics.signups(this.shownSeasonID())] : [], () => {
      this.list.reload();
      this.withdrawnList.reload();
    });
  }
}
