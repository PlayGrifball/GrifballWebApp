import { DatePipe } from '@angular/common';
import { ChangeDetectionStrategy, Component, inject, signal } from '@angular/core';
import { MatFormFieldModule } from '@angular/material/form-field';
import { MatSelectModule } from '@angular/material/select';
import { RouterLink } from '@angular/router';
import type { StaffMatchPlayerDto } from '@api/models';
import { SkeletonComponent } from '@shared/skeleton/skeleton.component';
import { LateLeagueStaffMatchesStore } from './lateLeagueStaffMatches.store';

/** The players picked to swap in a match: one of each side. */
interface Swap {
  home?: number;
  away?: number;
}

/** What staff are asked to confirm on a match: ending it for a side, or calling it off (with its players requeued or not). */
export type MatchAction = 'endHome' | 'endAway' | 'cancel' | 'requeue';

/** What each action asks, and the button that says yes. */
export const ACTION_WORDS: Record<MatchAction, { question: string; yes: string }> = {
  endHome: { question: 'End this match as a Home win? It counts as a game played and changes every player\'s MMR and record.', yes: 'Yes, end as Home win' },
  endAway: { question: 'End this match as an Away win? It counts as a game played and changes every player\'s MMR and record.', yes: 'Yes, end as Away win' },
  cancel: { question: 'Call this match off? Nothing is counted.', yes: 'Yes, cancel the match' },
  requeue: { question: 'Call this match off and put its players back in the queue? Nothing is counted.', yes: 'Yes, cancel and requeue players' },
};

/**
 * The staff's panel of Late League matches being played, on the Late League page: each with its players by side, and ending
 * it with a winner (decided by staff: it counts as a game played, with no box score), calling it off with its players back in
 * the queue or not (each asks first), and swapping two players between the sides.
 */
@Component({
  selector: 'app-late-league-staff-matches',
  templateUrl: 'lateLeagueStaffMatches.component.html',
  styleUrl: 'lateLeagueStaffMatches.component.scss',
  imports: [RouterLink, DatePipe, MatFormFieldModule, MatSelectModule, SkeletonComponent],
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

  /** The match being asked about, and what to do to it. */
  readonly confirming = signal<{ matchID: number; action: MatchAction } | null>(null);

  /** What staff are asked about the match, if anything. */
  asking(matchID: number): MatchAction | null {
    const asked = this.confirming();
    return asked?.matchID === matchID ? asked.action : null;
  }

  readonly words = ACTION_WORDS;

  /** Asks first: ending or canceling a match can't be undone. */
  ask(matchID: number, action: MatchAction): void {
    this.confirming.set({ matchID, action });
  }

  keep(): void {
    this.confirming.set(null);
  }

  /** Does what was asked about the match. */
  confirm(matchID: number): void {
    const action = this.asking(matchID);
    this.confirming.set(null);
    if (action === 'endHome' || action === 'endAway')
      this.store.end(matchID, action === 'endHome' ? 'Home' : 'Away');
    else if (action !== null)
      this.store.cancel(matchID, action === 'requeue');
  }

  /** The player picked on a side of a match to swap (none for the empty choice). */
  pick(matchID: number, side: 'home' | 'away', userID: number | null): void {
    this.swaps.update(all => ({ ...all, [matchID]: { ...all[matchID], [side]: userID ?? undefined } }));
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
