import { computed, inject, Injectable } from '@angular/core';
import { rxResource } from '@angular/core/rxjs-interop';
import type { GamertagClaimDto } from '@api/models';
import { GamertagClaimsService } from '@api/services/gamertag-claims.service';
import { liveReload } from '@core/live/liveReload';
import { LiveTopics } from '@core/live/liveTopics';
import { resourceView } from '@shared/resourceView';

/** What waits for a sysadmin: the gamertag claims to decide. One per page (the component provides it). */
@Injectable()
export class SysAdminStore {
  private readonly api = inject(GamertagClaimsService);
  private readonly claims = resourceView(rxResource({ stream: () => this.api.getGamertagClaims({ status: 'Pending' }) }), [] as GamertagClaimDto[]);

  /** How many; 0 too while loading or when they couldn't be read: the page is of links, which work without it. */
  readonly pendingClaims = computed(() => this.claims.value().length);

  constructor() {
    liveReload(() => [LiveTopics.staffClaims], () => this.claims.reload());
  }
}
