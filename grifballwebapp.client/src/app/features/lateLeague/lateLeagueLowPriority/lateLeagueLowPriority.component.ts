import { ChangeDetectionStrategy, Component, effect, inject, signal } from '@angular/core';
import { RouterLink } from '@angular/router';
import type { LowPriorityPlayerDto, QuickSearchPlayerDto } from '@api/models';
import { SearchBoxComponent } from '@shared/searchBox/searchBox.component';
import { SkeletonComponent } from '@shared/skeleton/skeleton.component';
import { LateLeagueLowPriorityStore } from './lateLeagueLowPriority.store';

/** The most games a low priority lasts (the API's User.MaxLowPriorityGames). */
export const MAX_GAMES = 50;

/**
 * The staff's Late League low priority panel, on the Late League page: who is on it and for how many more games, taking
 * one off it, and finding a player to put on it (or change their games). Going on it forfeits a game, which the API
 * applies and this reports.
 */
@Component({
  selector: 'app-late-league-low-priority',
  templateUrl: 'lateLeagueLowPriority.component.html',
  styleUrl: 'lateLeagueLowPriority.component.scss',
  imports: [RouterLink, SearchBoxComponent, SkeletonComponent],
  changeDetection: ChangeDetectionStrategy.OnPush,
  providers: [LateLeagueLowPriorityStore],
})
export class LateLeagueLowPriorityComponent {
  private readonly store = inject(LateLeagueLowPriorityStore);

  readonly maxGames = MAX_GAMES;
  readonly players = this.store.players;
  readonly failed = this.store.failed;
  readonly busy = this.store.busy;
  readonly message = this.store.message;
  readonly candidates = this.store.candidates;

  /** What is typed to find a player. */
  readonly query = signal('');
  /** The player picked to set. */
  readonly picked = signal<QuickSearchPlayerDto | null>(null);
  /** The games to set for the picked player. */
  readonly games = signal(3);

  constructor() {
    effect(() => this.store.find(this.query()));
  }

  pick(player: QuickSearchPlayerDto): void {
    this.picked.set(player);
    this.store.clearCandidates();
  }

  unpick(): void {
    this.picked.set(null);
  }

  onGames(event: Event): void {
    const value = Number.parseInt((event.target as HTMLInputElement).value, 10);
    this.games.set(Number.isNaN(value) ? 0 : Math.min(MAX_GAMES, Math.max(0, value)));
  }

  /** The picked player on low priority for the games given. */
  set(event: Event): void {
    event.preventDefault();
    const player = this.picked();
    if (!player || this.games() < 1)
      return;
    this.store.set(player.userID, player.name, this.games());
    this.picked.set(null);
    this.query.set('');
  }

  lift(player: LowPriorityPlayerDto): void {
    this.store.set(player.userID, nameOf(player), 0);
  }

  nameOf = nameOf;
}

/** A listed player's name, or their user number when they have none. */
function nameOf(player: LowPriorityPlayerDto): string {
  return player.name ?? `User ${player.userID}`;
}
