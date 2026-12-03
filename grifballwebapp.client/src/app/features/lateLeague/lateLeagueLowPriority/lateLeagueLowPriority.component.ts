import { ChangeDetectionStrategy, Component, effect, inject, signal } from '@angular/core';
import { FormControl, ReactiveFormsModule, Validators } from '@angular/forms';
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
  imports: [ReactiveFormsModule, RouterLink, SearchBoxComponent, SkeletonComponent],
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
  /** The games to set for the picked player: 1 to the most a low priority lasts. */
  readonly games = new FormControl<number | null>(3, [Validators.required, Validators.min(1), Validators.max(MAX_GAMES)]);

  constructor() {
    effect(() => this.store.find(this.query()));
  }

  pick(player: QuickSearchPlayerDto): void {
    this.picked.set(player);
    this.store.clearCandidates();
  }

  /** Back to the search, afresh. */
  unpick(): void {
    this.picked.set(null);
    this.query.set('');
  }

  /** The picked player on low priority for the games given; the pick is kept until it is saved, so a refusal can be tried again. */
  set(event: Event): void {
    event.preventDefault();
    const player = this.picked();
    const games = this.games.value;
    if (!player || this.games.invalid || games === null)
      return;
    this.store.set(player.userID, player.name, games, () => this.unpick());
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
