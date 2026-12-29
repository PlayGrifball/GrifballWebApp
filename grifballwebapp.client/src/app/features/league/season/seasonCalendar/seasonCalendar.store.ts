import { computed, inject, Injectable, linkedSignal } from '@angular/core';
import { rxResource } from '@angular/core/rxjs-interop';
import type { SeasonCalendarDto, SeasonLiveDto } from '@api/models';
import { MatchPlannerService } from '@api/services/match-planner.service';
import { liveData } from '@core/live/liveReload';
import { seasonTopics } from '@core/live/liveTopics';
import { resourceView } from '@shared/resourceView';
import { StoreInput } from '@shared/storeInput';

interface Loaded {
  seasonID: number | undefined;
  calendar: SeasonCalendarDto | null;
}

/** A season's calendar: its matches with a time, the playoffs' too, and its own dates. One per calendar (the component provides it). */
@Injectable()
export class SeasonCalendarStore {
  private readonly api = inject(MatchPlannerService);

  /** The season (0: none): the component's input. */
  readonly seasonID = new StoreInput<number>();
  /** How many changes the viewer has made to the season's matches, the component's input: each reads the calendar again. */
  readonly changes = new StoreInput<number>();

  /** Loaded again for each season: a new one cancels the request still on its way. */
  private readonly loaded = resourceView(rxResource({
    params: () => {
      const seasonID = this.seasonID.value();
      return seasonID ? { seasonID, changes: this.changes.value() } : undefined;
    },
    stream: ({ params }) => this.api.getSeasonCalendar({ seasonID: params.seasonID }),
  }), null);
  /** The season's last calendar read or pushed: kept while it is read again, and when that fails. */
  private readonly calendar = linkedSignal<Loaded, SeasonCalendarDto | null>({
    source: () => ({ seasonID: this.seasonID.value(), calendar: this.loaded.value() }),
    computation: ({ seasonID, calendar }, previous) => calendar ?? (previous?.source.seasonID === seasonID ? previous?.value ?? null : null),
  });
  readonly matches = computed(() => this.calendar()?.matches ?? []);
  /** The season's own dates; null for an imported season, which has none, and until they load. */
  readonly dates = computed(() => this.calendar()?.dates ?? null);
  /** Nothing to show yet: the season's first calendar is on its way. */
  readonly firstLoad = computed(() => this.calendar() === null && this.loaded.firstLoad());
  /** Nothing to show: the season's calendar has never been read, and the last try failed. */
  readonly failing = computed(() => this.calendar() === null && this.loaded.failing());

  constructor() {
    // A match made, moved or played, the playoffs' too: the calendar as it is now comes with it
    liveData<SeasonLiveDto>(() => seasonTopics(this.seasonID.value()), season => {
      if (season.seasonID === this.seasonID.value())
        this.loaded.set(season.calendar);
      return true;
    }, () => this.loaded.reload());
  }
}
