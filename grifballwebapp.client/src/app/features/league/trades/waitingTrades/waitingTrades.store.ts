import { inject, Injectable } from '@angular/core';
import { rxResource } from '@angular/core/rxjs-interop';
import { TradesService } from '@api/services/trades.service';
import { liveReload } from '@core/live/liveReload';
import { LiveTopics } from '@core/live/liveTopics';
import { resourceView } from '@shared/resourceView';

/** The trades waiting for staff, in every season. One per page (the component provides it). */
@Injectable()
export class WaitingTradesStore {
  private readonly api = inject(TradesService);

  private readonly loaded = resourceView(rxResource({ stream: () => this.api.getWaitingTrades() }), []);
  readonly trades = this.loaded.value;
  readonly firstLoad = this.loaded.firstLoad;
  readonly failed = this.loaded.failed;

  constructor() {
    liveReload(() => [LiveTopics.staffTrades], () => this.reload());
  }

  reload(): void {
    this.loaded.reload();
  }
}
