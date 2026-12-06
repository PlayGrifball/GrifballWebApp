import { inject, Injectable } from '@angular/core';
import { rxResource } from '@angular/core/rxjs-interop';
import { TeamStandingsService } from '@api/services/team-standings.service';
import { resourceView } from '@shared/resourceView';
import { StoreInput } from '@shared/storeInput';

/** A season's standings week by week, loaded again for each season (none for 0). The component provides it. */
@Injectable()
export class StandingsRaceStore {
  private readonly api = inject(TeamStandingsService);

  /** The season page's season (0: none yet): the component's input. */
  readonly seasonID = new StoreInput<number>();

  private readonly race = resourceView(rxResource({
    params: () => this.seasonID.value() || undefined,
    stream: ({ params: seasonID }) => this.api.getStandingsRace({ seasonID }),
  }), null);

  /** The race; null until loaded, or when it failed to. */
  readonly data = this.race.value;
}
