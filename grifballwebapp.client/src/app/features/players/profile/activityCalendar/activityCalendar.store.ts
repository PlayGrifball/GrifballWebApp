import { inject, Injectable } from '@angular/core';
import { rxResource } from '@angular/core/rxjs-interop';
import { ProfileChartsService } from '@api/services/profile-charts.service';
import { nullWhenNotFound } from '@core/http/nullWhenNotFound';
import { resourceView } from '@shared/resourceView';
import { StoreInput } from '@shared/storeInput';

/** The nights a player played on: loaded for the player shown, again for another (the component provides it). */
@Injectable()
export class ActivityCalendarStore {
  private readonly api = inject(ProfileChartsService);

  /** The player shown: the component's input. */
  readonly userID = new StoreInput<number>();

  private readonly activity = resourceView(rxResource({
    params: () => this.userID.value(),
    stream: ({ params }) => this.api.getPlayerActivity({ userID: params }).pipe(nullWhenNotFound()),
  }), null);

  /** The nights, oldest first; null until loaded, for no such player, or when they failed to load. */
  readonly days = this.activity.value;
}
