import { inject, Injectable } from '@angular/core';
import { rxResource } from '@angular/core/rxjs-interop';
import type { LeaderboardFilter } from '@api/models';
import { LeaderboardsService } from '@api/services/leaderboards.service';
import { resourceView } from '@shared/resourceView';
import { StoreInput } from '@shared/storeInput';

/** The top players' careers by game, for the formats chosen: loaded again when they change (the component provides it). */
@Injectable()
export class ByGameChartStore {
  private readonly api = inject(LeaderboardsService);

  /** The formats counted: the page's choice. */
  readonly formats = new StoreInput<LeaderboardFilter[]>();

  private readonly charts = resourceView(rxResource({
    params: () => this.formats.value(),
    stream: ({ params }) => this.api.getLeaderboardCharts({ formats: params.length ? params : undefined }),
  }), null);

  /** The top players by game; null until loaded, or when they failed to. */
  readonly data = this.charts.value;
}
