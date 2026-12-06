import { inject, Injectable } from '@angular/core';
import { rxResource } from '@angular/core/rxjs-interop';
import { LateLeagueActivityService } from '@api/services/late-league-activity.service';
import { resourceView } from '@shared/resourceView';

/** How many nights back the chart shows. */
export const ACTIVITY_DAYS = 60;

/** Late League's last nights, matches and players a night: loaded once a chart (the component provides it). */
@Injectable()
export class LateLeagueActivityStore {
  private readonly api = inject(LateLeagueActivityService);

  private readonly activity = resourceView(rxResource({
    stream: () => this.api.getLateLeagueActivity({ days: ACTIVITY_DAYS }),
  }), []);

  /** The nights played on, oldest first; none until loaded, or when they failed to. */
  readonly nights = this.activity.value;
}
