import { inject, Injectable } from '@angular/core';
import { rxResource } from '@angular/core/rxjs-interop';
import { TradesService } from '@api/services/trades.service';
import { liveReload } from '@core/live/liveReload';
import { LiveTopics } from '@core/live/liveTopics';
import { resourceView } from '@shared/resourceView';
import { StoreInput } from '@shared/storeInput';
import { SeasonSummaryService } from '../seasonSummary';

/** A season's trades the viewer may see, and its name. One per page (the component provides it). */
@Injectable()
export class SeasonTradesStore {
  private readonly api = inject(TradesService);
  private readonly summaries = inject(SeasonSummaryService);

  /** The season: the component's input. */
  readonly seasonID = new StoreInput<number>();

  private readonly loadedSummary = resourceView(rxResource({
    params: () => this.seasonID.value(),
    stream: ({ params }) => this.summaries.get(params),
  }), null);
  /** Null while it loads, or when it failed: the page only names the season without it. */
  readonly summary = this.loadedSummary.value;

  private readonly loaded = resourceView(rxResource({
    params: () => this.seasonID.value(),
    stream: ({ params }) => this.api.getSeasonTrades({ seasonID: params }),
  }), []);
  readonly trades = this.loaded.value;
  readonly firstLoad = this.loaded.firstLoad;
  readonly failed = this.loaded.failed;

  constructor() {
    // A trade moved on, or a roster or captain changed: whether it can still happen, and who may say so
    liveReload(() => {
      const seasonID = this.seasonID.value();
      return seasonID ? [LiveTopics.trades(seasonID), LiveTopics.teams(seasonID)] : [];
    }, () => this.reload());
  }

  reload(): void {
    this.loaded.reload();
  }
}
