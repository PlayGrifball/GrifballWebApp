import { DatePipe } from '@angular/common';
import { ChangeDetectionStrategy, Component, effect, inject, signal } from '@angular/core';
import { RouterLink } from '@angular/router';
import type { QuickSearchPlayerDto, StaffQueuedPlayerDto } from '@api/models';
import { SearchBoxComponent } from '@shared/searchBox/searchBox.component';
import { SkeletonComponent } from '@shared/skeleton/skeleton.component';
import { LateLeagueStaffQueueStore } from './lateLeagueStaffQueue.store';

/**
 * The staff's Late League queue panel, on the Late League page: who is queued, adding a player (found by name), taking one off,
 * and clearing the queue, which asks first.
 */
@Component({
  selector: 'app-late-league-staff-queue',
  templateUrl: 'lateLeagueStaffQueue.component.html',
  styleUrl: 'lateLeagueStaffQueue.component.scss',
  imports: [RouterLink, DatePipe, SearchBoxComponent, SkeletonComponent],
  changeDetection: ChangeDetectionStrategy.OnPush,
  providers: [LateLeagueStaffQueueStore],
})
export class LateLeagueStaffQueueComponent {
  private readonly store = inject(LateLeagueStaffQueueStore);

  readonly players = this.store.players;
  readonly failed = this.store.failed;
  readonly busy = this.store.busy;
  readonly message = this.store.message;
  readonly candidates = this.store.candidates;

  /** What is typed to find a player. */
  readonly query = signal('');
  /** Clearing the queue asks first. */
  readonly confirmingClear = signal(false);

  constructor() {
    effect(() => this.store.find(this.query()));
  }

  add(player: QuickSearchPlayerDto): void {
    this.store.add(player.userID, player.name);
    this.store.clearCandidates();
    this.query.set('');
  }

  remove(player: StaffQueuedPlayerDto): void {
    this.store.remove(player.userID, nameOf(player));
  }

  askToClear(): void {
    this.confirmingClear.set(true);
  }

  keep(): void {
    this.confirmingClear.set(false);
  }

  clear(): void {
    this.confirmingClear.set(false);
    this.store.clear();
  }

  nameOf = nameOf;
}

/** A queued player's name, or their user number when they have none. */
function nameOf(player: StaffQueuedPlayerDto): string {
  return player.name ?? `User ${player.userID}`;
}
