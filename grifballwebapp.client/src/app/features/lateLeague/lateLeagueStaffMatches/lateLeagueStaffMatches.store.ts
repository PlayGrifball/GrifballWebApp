import { isPlatformBrowser } from '@angular/common';
import { HttpErrorResponse } from '@angular/common/http';
import { inject, Injectable, PLATFORM_ID, signal } from '@angular/core';
import type { MatchedSide, StaffMatchDto } from '@api/models';
import { LateLeagueStaffService } from '@api/services/late-league-staff.service';
import { liveReload } from '@core/live/liveReload';
import { LiveTopics } from '@core/live/liveTopics';
import { errorText } from '@shared/errorText';
import { Observable } from 'rxjs';
import { playerCount } from '../playerCount';

/**
 * The matches being played, for the staff: loaded again when a match starts, ends or changes (live), and ending one with a
 * winner, calling it off (its players back at the front of the queue or not), and swapping two players between its sides.
 * The API holds the rules; this says what came of each change. One per panel (the component provides it).
 */
@Injectable()
export class LateLeagueStaffMatchesStore {
  private readonly api = inject(LateLeagueStaffService);

  private readonly _matches = signal<StaffMatchDto[] | null>(null);
  readonly matches = this._matches.asReadonly();
  private readonly _failed = signal(false);
  /** The matches could not be loaded. */
  readonly failed = this._failed.asReadonly();
  private readonly _busy = signal(false);
  /** A change is under way. */
  readonly busy = this._busy.asReadonly();
  private readonly _message = signal<string | null>(null);
  /** What came of the last change. */
  readonly message = this._message.asReadonly();

  constructor() {
    // Staff only, and live: nothing on the server
    if (!isPlatformBrowser(inject(PLATFORM_ID)))
      return;
    liveReload(() => [LiveTopics.lateLeague, LiveTopics.queue], () => this.load());
    this.load();
  }

  load(): void {
    this.api.getStaffLateLeagueMatches().subscribe({
      next: matches => {
        this._matches.set(matches);
        this._failed.set(false);
      },
      error: () => this._failed.set(this.matches() === null),
    });
  }

  /** The match ended with the side that won, decided by staff. */
  end(matchID: number, winner: MatchedSide): void {
    this.change(this.api.endStaffLateLeagueMatch({ matchID, body: { winner } }), `Match #${matchID} ended: ${winner} won, decided by staff.`);
  }

  /** The match called off, its players back at the front of the queue when asked. */
  cancel(matchID: number, requeue: boolean): void {
    this.change(this.api.cancelStaffLateLeagueMatch({ matchID, body: { requeue } }), `Match #${matchID} canceled.`, result =>
      requeue ? `Match #${matchID} canceled; ${playerCount(result.requeued)} back at the front of the queue.` : null);
  }

  /** The two players changed sides. */
  swap(matchID: number, userID: number, otherUserID: number): void {
    this.change(this.api.swapStaffLateLeagueMatchPlayers({ matchID, body: { userID, otherUserID } }), `Swapped the two players in match #${matchID}.`);
  }

  private change<T>(request: Observable<T>, done: string, say?: (result: T) => string | null): void {
    this._busy.set(true);
    this._message.set(null);
    request.subscribe({
      next: result => {
        this._message.set(say?.(result) ?? done);
        this._busy.set(false);
        this.load();
      },
      error: (err: HttpErrorResponse) => {
        this._message.set(errorText(err, 'Something went wrong, try again'));
        this._busy.set(false);
        // What it said may be out of date: the match may be over
        this.load();
      },
    });
  }
}
