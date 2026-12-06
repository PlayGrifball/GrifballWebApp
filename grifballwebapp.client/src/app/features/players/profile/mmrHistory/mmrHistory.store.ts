import { inject, Injectable } from '@angular/core';
import { rxResource } from '@angular/core/rxjs-interop';
import { ProfileChartsService } from '@api/services/profile-charts.service';
import { nullWhenNotFound } from '@core/http/nullWhenNotFound';
import { resourceView } from '@shared/resourceView';
import { StoreInput } from '@shared/storeInput';

/** A player's Late League MMR over time: loaded for the player shown, again for another (the component provides it). */
@Injectable()
export class MmrHistoryStore {
  private readonly api = inject(ProfileChartsService);

  /** The player shown: the component's input. */
  readonly userID = new StoreInput<number>();

  private readonly history = resourceView(rxResource({
    params: () => this.userID.value(),
    stream: ({ params }) => this.api.getMmrHistory({ userID: params }).pipe(nullWhenNotFound()),
  }), null);

  /** The MMR history; null until loaded, for no such player, or when it failed to load. */
  readonly data = this.history.value;
}
