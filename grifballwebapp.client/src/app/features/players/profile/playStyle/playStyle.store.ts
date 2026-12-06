import { inject, Injectable } from '@angular/core';
import { rxResource } from '@angular/core/rxjs-interop';
import { LeaderboardsService } from '@api/services/leaderboards.service';
import { resourceView } from '@shared/resourceView';

/** The league as a whole, to set a player's play style against: loaded once a panel (the component provides it). */
@Injectable()
export class PlayStyleStore {
  private readonly api = inject(LeaderboardsService);

  private readonly charts = resourceView(rxResource({
    stream: () => this.api.getLeaderboardCharts(),
  }), null);

  /** The league's totals, across games and by game; null until loaded, or when they failed to. */
  readonly league = this.charts.value;
}
