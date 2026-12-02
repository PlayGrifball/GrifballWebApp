import { DatePipe } from '@angular/common';
import { ChangeDetectionStrategy, Component, inject, signal } from '@angular/core';
import { RouterLink } from '@angular/router';
import type { MatchedSide, StaffMatchPlayerDto } from '@api/models';
import { SkeletonComponent } from '@shared/skeleton/skeleton.component';
import { LateLeagueStaffMatchesStore } from './lateLeagueStaffMatches.store';

/** The players picked to swap in a match: one of each side. */
interface Swap {
  home?: number;
  away?: number;
}

/**
 * The staff's panel of Late League matches being played, on the Late League page: each with its players by side, and ending
 * it with a winner (decided by staff: it counts as a game played, with no box score), calling it off with its players back in
 * the queue or not, and swapping two players between the sides.
 */
@Component({
  selector: 'app-late-league-staff-matches',
  templateUrl: 'lateLeagueStaffMatches.component.html',
  styleUrl: 'lateLeagueStaffMatches.component.scss',
  imports: [RouterLink, DatePipe, SkeletonComponent],
  changeDetection: ChangeDetectionStrategy.OnPush,
  providers: [LateLeagueStaffMatchesStore],
})
export class LateLeagueStaffMatchesComponent {
  private readonly store = inject(LateLeagueStaffMatchesStore);

  readonly matches = this.store.matches;
  readonly failed = this.store.failed;
  readonly busy = this.store.busy;
  readonly message = this.store.message;

  /** The players picked to swap, by match. */
  readonly swaps = signal<Record<number, Swap>>({});

  end(matchID: number, winner: MatchedSide): void {
    this.store.end(matchID, winner);
  }

  cancel(matchID: number, requeue: boolean): void {
    this.store.cancel(matchID, requeue);
  }

  /** The player picked on a side of a match to swap (none for the empty choice). */
  pick(matchID: number, side: 'home' | 'away', event: Event): void {
    const value = Number.parseInt((event.target as HTMLSelectElement).value, 10);
    this.swaps.update(all => ({ ...all, [matchID]: { ...all[matchID], [side]: Number.isNaN(value) ? undefined : value } }));
  }

  /** Both sides have a player picked. */
  canSwap(matchID: number): boolean {
    const swap = this.swaps()[matchID];
    return swap?.home !== undefined && swap.away !== undefined;
  }

  swap(matchID: number): void {
    const swap = this.swaps()[matchID];
    if (swap?.home === undefined || swap.away === undefined)
      return;
    this.store.swap(matchID, swap.home, swap.away);
    this.swaps.update(all => ({ ...all, [matchID]: {} }));
  }

  nameOf = nameOf;
}

/** A player's name, or their user number when they have none. */
function nameOf(player: StaffMatchPlayerDto): string {
  return player.name ?? `User ${player.userID}`;
}
