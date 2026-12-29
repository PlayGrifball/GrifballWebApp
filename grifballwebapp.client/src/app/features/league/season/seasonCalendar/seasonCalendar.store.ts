import { computed, inject, Injectable } from '@angular/core';
import { rxResource } from '@angular/core/rxjs-interop';
import { MatchPlannerService } from '@api/services/match-planner.service';
import { liveReload } from '@core/live/liveReload';
import { LiveTopics } from '@core/live/liveTopics';
import { resourceView } from '@shared/resourceView';
import { StoreInput } from '@shared/storeInput';

/** A season's calendar: its matches with a time, the playoffs' too, and its own dates. One per calendar (the component provides it). */
@Injectable()
export class SeasonCalendarStore {
  private readonly api = inject(MatchPlannerService);

  /** The season (0: none): the component's input. */
  readonly seasonID = new StoreInput<number>();

  /** Loaded again for each season: a new one cancels the request still on its way. */
  private readonly calendar = resourceView(rxResource({
    params: () => this.seasonID.value() || undefined,
    stream: ({ params: seasonID }) => this.api.getSeasonCalendar({ seasonID }),
  }), null);
  readonly matches = computed(() => this.calendar.value()?.matches ?? []);
  /** The season's own dates; null for an imported season, which has none, and until they load. */
  readonly dates = computed(() => this.calendar.value()?.dates ?? null);
  readonly firstLoad = this.calendar.firstLoad;
  readonly failing = this.calendar.failing;

  constructor() {
    // A match made, moved or played, in the season or its bracket, which has a topic of its own
    liveReload(() => {
      const seasonID = this.seasonID.value();
      return seasonID ? [LiveTopics.season(seasonID), LiveTopics.bracket(seasonID)] : [];
    }, () => this.calendar.reload());
  }
}
