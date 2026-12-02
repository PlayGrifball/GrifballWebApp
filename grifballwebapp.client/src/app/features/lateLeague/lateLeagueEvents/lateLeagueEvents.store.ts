import { inject, Injectable } from '@angular/core';
import { rxResource } from '@angular/core/rxjs-interop';
import { LateLeagueEventsService } from '@api/services/late-league-events.service';
import { liveReload } from '@core/live/liveReload';
import { LiveTopics } from '@core/live/liveTopics';
import { resourceView } from '@shared/resourceView';

/** The Late League events: the current ones, the upcoming ones and the past ones. One per section (the component provides it). */
@Injectable()
export class LateLeagueEventsStore {
  private readonly api = inject(LateLeagueEventsService);

  private readonly loaded = resourceView(rxResource({
    stream: () => this.api.getLateLeagueEvents(),
  }), null);

  readonly events = this.loaded.value;
  readonly firstLoad = this.loaded.firstLoad;
  readonly failed = this.loaded.failing;

  constructor() {
    // An event made, changed or deleted, or a game that changes the standings: shown again, in place
    liveReload(() => [LiveTopics.lateLeagueEvents], () => this.loaded.reload());
  }
}
