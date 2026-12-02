import { HttpErrorResponse } from '@angular/common/http';
import { computed, inject, Injectable, signal } from '@angular/core';
import { rxResource } from '@angular/core/rxjs-interop';
import type { LateLeagueEventDetailDto } from '@api/models';
import { LateLeagueEventsService } from '@api/services/late-league-events.service';
import { nullWhenNotFound } from '@core/http/nullWhenNotFound';
import { liveReload } from '@core/live/liveReload';
import { LiveTopics } from '@core/live/liveTopics';
import { reloadAtBoundaries } from '../reloadAtBoundaries';
import { AppLog } from '@core/telemetry/appLog';
import { errorText } from '@shared/errorText';
import { resourceView } from '@shared/resourceView';
import { StoreInput } from '@shared/storeInput';
import { finalize } from 'rxjs';

/** One Late League event with its standings: shown, loaded again as games are decided, and deleted by staff. One per page (the component provides it). */
@Injectable()
export class LateLeagueEventStore {
  private readonly api = inject(LateLeagueEventsService);
  private readonly log = inject(AppLog);

  /** The event: the component's input. */
  readonly lateLeagueEventID = new StoreInput<number>();

  private readonly loaded = resourceView(rxResource({
    params: () => this.lateLeagueEventID.value(),
    stream: ({ params: lateLeagueEventID }) => this.api.getLateLeagueEvent({ lateLeagueEventID }).pipe(nullWhenNotFound()),
  }), null as LateLeagueEventDetailDto | null);

  readonly detail = this.loaded.value;
  readonly firstLoad = this.loaded.firstLoad;
  readonly failed = this.loaded.failing;
  /** The server answered that there is no such event. */
  readonly missing = computed(() => this.loaded.resolved() && this.loaded.value() === null);

  private readonly _busy = signal(false);
  /** A delete is on its way. */
  readonly busy = this._busy.asReadonly();
  private readonly _error = signal('');
  /** Why the last delete failed. */
  readonly error = this._error.asReadonly();

  constructor() {
    // Its own changes, and every game decided: shown again, in place
    liveReload(() => [LiveTopics.lateLeagueEvents], () => this.loaded.reload());
    // Its start and end change what it is without a change to push
    reloadAtBoundaries(() => { const e = this.detail()?.event; return e ? [e.startsAt, e.endsAt] : []; }, () => this.loaded.reload());
  }

  /** Deletes the event (before it starts); `done` runs once it is gone. */
  delete(lateLeagueEventID: number, done: () => void): void {
    this._busy.set(true);
    this._error.set('');
    this.api.deleteLateLeagueEvent({ lateLeagueEventID }).pipe(finalize(() => this._busy.set(false))).subscribe({
      next: done,
      error: (error: HttpErrorResponse) => {
        this._error.set(errorText(error, 'Failed to delete the event'));
        this.log.error('Failed to delete the Late League event', error);
      },
    });
  }
}
