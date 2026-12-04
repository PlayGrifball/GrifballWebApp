import { isPlatformBrowser } from '@angular/common';
import { HttpErrorResponse } from '@angular/common/http';
import { inject, Injectable, PLATFORM_ID, signal } from '@angular/core';
import type { StaffQueuedPlayerDto } from '@api/models';
import { LateLeagueStaffService } from '@api/services/late-league-staff.service';
import { liveReload } from '@core/live/liveReload';
import { LiveTopics } from '@core/live/liveTopics';
import { errorText } from '@shared/errorText';
import { Observable } from 'rxjs';
import { playerCount } from '../playerCount';
import { playerSearch } from '../playerSearch';

/**
 * The Late League queue, for the staff: who is in it (loaded again when it changes, live), adding a player (by the rules of joining: a
 * gamertag, not in a match, not banned), taking one off, and clearing it. The API holds the rules; this says what came of each change.
 * One per panel (the component provides it).
 */
@Injectable()
export class LateLeagueStaffQueueStore {
  private readonly api = inject(LateLeagueStaffService);
  private readonly finder = playerSearch();

  private readonly _players = signal<StaffQueuedPlayerDto[] | null>(null);
  readonly players = this._players.asReadonly();
  private readonly _failed = signal(false);
  /** The queue could not be loaded. */
  readonly failed = this._failed.asReadonly();
  private readonly _busy = signal(false);
  /** A change is under way. */
  readonly busy = this._busy.asReadonly();
  private readonly _message = signal<string | null>(null);
  /** What came of the last change. */
  readonly message = this._message.asReadonly();
  /** The players the last search found, to pick from. */
  readonly candidates = this.finder.candidates;

  constructor() {
    if (!isPlatformBrowser(inject(PLATFORM_ID)))
      return;
    liveReload(() => [LiveTopics.queue], () => this.load());
    this.load();
  }

  load(): void {
    this.api.getStaffLateLeagueQueue().subscribe({
      next: players => {
        this._players.set(players);
        this._failed.set(false);
      },
      error: () => this._failed.set(this.players() === null),
    });
  }

  /** Looks for players by name, for the staff to pick one. */
  find(term: string): void {
    this.finder.find(term);
  }

  clearCandidates(): void {
    this.finder.clear();
  }

  add(userID: number, name: string): void {
    this.change(this.api.addStaffLateLeagueQueuePlayer({ userID }), `${name} is in the queue.`);
  }

  remove(userID: number, name: string): void {
    this.change(this.api.removeStaffLateLeagueQueuePlayer({ userID }), `${name} is off the queue.`);
  }

  clear(): void {
    this.change(this.api.clearStaffLateLeagueQueue(), 'The queue is cleared.', result =>
      `The queue is cleared: ${playerCount(result.removed)} taken off it.`);
  }

  private change<T>(request: Observable<T>, done: string, say?: (result: T) => string): void {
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
        this.load();
      },
    });
  }
}
