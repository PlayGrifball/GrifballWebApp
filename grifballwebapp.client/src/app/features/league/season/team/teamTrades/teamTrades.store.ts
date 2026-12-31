import { inject, Injectable } from '@angular/core';
import { rxResource } from '@angular/core/rxjs-interop';
import { TradesService } from '@api/services/trades.service';
import { liveReload } from '@core/live/liveReload';
import { LiveTopics } from '@core/live/liveTopics';
import { resourceView } from '@shared/resourceView';
import { StoreInput } from '@shared/storeInput';

/** A team's trades, and what its captain can offer. One per team page's section (the component provides it). */
@Injectable()
export class TeamTradesStore {
  private readonly api = inject(TradesService);

  readonly teamID = new StoreInput<number>();
  readonly seasonID = new StoreInput<number>();

  private readonly loaded = resourceView(rxResource({
    params: () => this.teamID.value(),
    stream: ({ params }) => this.api.getTeamTrades({ teamID: params }),
  }), null);
  /** Null while it loads, or when it failed. */
  readonly team = this.loaded.value;
  readonly failed = this.loaded.failed;

  constructor() {
    // A trade moved on, or a roster: who can be offered
    liveReload(() => {
      const seasonID = this.seasonID.value();
      return seasonID ? [LiveTopics.trades(seasonID), LiveTopics.teams(seasonID)] : [];
    }, () => this.reload());
  }

  reload(): void {
    this.loaded.reload();
  }
}
