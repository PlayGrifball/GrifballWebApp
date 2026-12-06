import { inject, Injectable } from '@angular/core';
import { rxResource } from '@angular/core/rxjs-interop';
import { MyProfileService } from '@api/services/my-profile.service';
import { StoreInput } from '@shared/storeInput';
import { resourceView } from '@shared/resourceView';
import { catchError, forkJoin, map, of } from 'rxjs';

/** A player on the team, as the team page knows them. */
export interface LineupPlayer {
  userID: number;
  gamertag: string;
  isCaptain: boolean;
}

/** A player whose Spartan stands in the row, and the address of its 3D model. */
export interface LineupSpartan extends LineupPlayer {
  url: string;
}

/**
 * Left to right: the captains in the middle, everyone else either side of them in roster order (the first to the left of
 * the middle, the next to the right, and so on outwards).
 */
export const lineupOrder = <T extends Pick<LineupPlayer, 'isCaptain'>>(players: readonly T[]): T[] => {
  const captains = players.filter(p => p.isCaptain);
  const others = players.filter(p => !p.isCaptain);
  const left: T[] = [];
  const right: T[] = [];
  others.forEach((p, i) => (i % 2 === 0 ? left : right).push(p));
  return [...left.reverse(), ...captains, ...right];
};

/** The render's time is in the address, so a new render is not shown from the cache of an old one. */
const modelUrl = (userID: number, renderedAt: string | null): string => {
  const version = renderedAt ? '?v=' + encodeURIComponent(renderedAt) : '';
  return `/api/users/${userID}/spartan/glb${version}`;
};

/** The team's players who have a 3D Spartan, in the order they stand; loaded again when the roster changes. */
@Injectable()
export class TeamSpartansStore {
  private readonly api = inject(MyProfileService);

  readonly players = new StoreInput<readonly LineupPlayer[]>();

  private readonly spartans = resourceView(rxResource({
    params: () => this.players.value(),
    stream: ({ params }) => params.length === 0 ? of([]) : forkJoin(params.map(player =>
      this.api.getUserSpartan({ userId: player.userID }).pipe(
        map(profile => profile.files.includes('glb') ? { ...player, url: modelUrl(player.userID, profile.renderedAt) } : null),
        // One player's Spartan that cannot be read leaves only them out
        catchError(() => of(null)),
      ))).pipe(map(found => lineupOrder(found.filter((s): s is LineupSpartan => s !== null)))),
  }), [] as LineupSpartan[]);

  /** The Spartans to stand in the row; none until loaded, and none for a team without any. */
  readonly lineup = this.spartans.value;
}
