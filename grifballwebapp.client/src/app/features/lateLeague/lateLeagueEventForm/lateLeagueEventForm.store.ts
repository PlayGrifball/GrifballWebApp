import { HttpErrorResponse } from '@angular/common/http';
import { computed, inject, Injectable, signal } from '@angular/core';
import { rxResource } from '@angular/core/rxjs-interop';
import type { LateLeagueEventDetailDto, LateLeagueEventDto, LateLeagueEventMedalDto, SaveLateLeagueEventRequest } from '@api/models';
import { LateLeagueEventsService } from '@api/services/late-league-events.service';
import { nullWhenNotFound } from '@core/http/nullWhenNotFound';
import { AppLog } from '@core/telemetry/appLog';
import { errorText } from '@shared/errorText';
import { resourceView } from '@shared/resourceView';
import { StoreInput } from '@shared/storeInput';
import { finalize, Observable } from 'rxjs';

/** A Late League event being made or changed: loading it, the medals to pick from, and saving it. One per page (the component provides it). */
@Injectable()
export class LateLeagueEventFormStore {
  private readonly api = inject(LateLeagueEventsService);
  private readonly log = inject(AppLog);

  /** The event being changed: the component's input; undefined for a new one. */
  readonly lateLeagueEventID = new StoreInput<number | undefined>();

  private readonly loaded = resourceView(rxResource({
    params: () => this.lateLeagueEventID.value(),
    stream: ({ params: lateLeagueEventID }) => this.api.getLateLeagueEvent({ lateLeagueEventID }).pipe(nullWhenNotFound()),
  }), null as LateLeagueEventDetailDto | null);
  readonly firstLoad = this.loaded.firstLoad;
  readonly failed = this.loaded.failing;
  readonly missing = computed(() => this.loaded.resolved() && this.loaded.value() === null);
  /** The event as the server has it; null for a new one. */
  readonly event = computed(() => this.loaded.value()?.event ?? null);

  private readonly medalList = resourceView(rxResource({
    stream: () => this.api.getLateLeagueEventMedals(),
  }), [] as LateLeagueEventMedalDto[]);
  /** The Halo medals a medal event may count. */
  readonly medals = this.medalList.value;
  readonly medalsFailed = this.medalList.failing;

  private readonly _busy = signal(false);
  /** A save is on its way. */
  readonly busy = this._busy.asReadonly();
  private readonly _error = signal('');
  /** Why the last save failed. */
  readonly error = this._error.asReadonly();

  /** Makes the event, or changes the one being edited; `done` gets it once saved. */
  save(request: SaveLateLeagueEventRequest, done: (event: LateLeagueEventDto) => void): void {
    const lateLeagueEventID = this.lateLeagueEventID.value();
    const saving: Observable<LateLeagueEventDto> = lateLeagueEventID === undefined
      ? this.api.createLateLeagueEvent({ body: request })
      : this.api.editLateLeagueEvent({ lateLeagueEventID, body: request });
    this._busy.set(true);
    this._error.set('');
    saving.pipe(finalize(() => this._busy.set(false))).subscribe({
      next: done,
      error: (error: HttpErrorResponse) => {
        this._error.set(errorText(error, 'Failed to save the event'));
        this.log.error('Failed to save the Late League event', error);
      },
    });
  }
}
