import { inject, Injectable } from '@angular/core';
import { rxResource } from '@angular/core/rxjs-interop';
import type { RosterChangeDto } from '@api/models';
import { RosterService } from '@api/services/roster.service';
import { liveReload } from '@core/live/liveReload';
import { LiveTopics } from '@core/live/liveTopics';
import { resourceView } from '@shared/resourceView';
import { StoreInput } from '@shared/storeInput';

/** A team's roster changes after the draft, as staff see them. One per panel (the component provides it). */
@Injectable()
export class RosterStaffStore {
  private readonly api = inject(RosterService);

  /** The team: the component's input. */
  readonly teamID = new StoreInput<number>();

  private readonly loaded = resourceView(rxResource({
    params: () => this.teamID.value(),
    stream: ({ params: teamID }) => this.api.getRosterChanges({ teamID }),
  }), [] as RosterChangeDto[]);
  /** The latest first. */
  readonly changes = this.loaded.value;
  readonly firstLoad = this.loaded.firstLoad;
  readonly failed = this.loaded.failed;

  constructor() {
    liveReload(() => {
      const teamID = this.teamID.value();
      return teamID ? [LiveTopics.team(teamID)] : [];
    }, () => this.reload());
  }

  reload(): void {
    this.loaded.reload();
  }
}
