import { ChangeDetectionStrategy, Component, computed, inject, input, linkedSignal, numberAttribute, signal } from '@angular/core';
import { MatButtonModule } from '@angular/material/button';
import { MatFormFieldModule } from '@angular/material/form-field';
import { MatSelectModule } from '@angular/material/select';
import { RouterLink } from '@angular/router';
import { TradeActionsStore } from '../../../trades/tradeList/tradeActions.store';
import { TradeListComponent } from '../../../trades/tradeList/tradeList.component';
import { TeamTradesStore } from './teamTrades.store';

/**
 * A team's trades: its captain offers one here and answers those offered to it; anyone sees the ones that were made. Nothing at
 * all for a viewer with neither.
 */
@Component({
  selector: 'app-team-trades',
  imports: [MatButtonModule, MatFormFieldModule, MatSelectModule, RouterLink, TradeListComponent],
  templateUrl: './teamTrades.component.html',
  styleUrl: './teamTrades.component.scss',
  changeDetection: ChangeDetectionStrategy.OnPush,
  providers: [TeamTradesStore, TradeActionsStore],
})
export class TeamTradesComponent {
  private readonly store = inject(TeamTradesStore);
  private readonly actions = inject(TradeActionsStore);

  // Numbers, though the route's (which the team page passes on) are text: the team is found by its ID among the season's
  readonly teamID = input.required({ transform: numberAttribute });
  readonly seasonID = input.required({ transform: numberAttribute });

  readonly team = this.store.team;
  readonly failed = this.store.failed;
  readonly busy = this.actions.busy;
  readonly error = this.actions.error;
  readonly offered = signal(false);

  /** The captain's own players who can be traded. */
  readonly mine = computed(() => this.team()?.teams.find(t => t.teamID === this.teamID())?.players ?? []);
  readonly otherTeams = computed(() => (this.team()?.teams ?? []).filter(t => t.teamID !== this.teamID() && t.players.length > 0));

  // What the captain picked, dropped when a player can no longer be: a reload that keeps them keeps the pick
  readonly player = linkedSignal<number[], number | null>({
    source: () => this.mine().map(p => p.userID),
    computation: (players, previous) => previous?.value && players.includes(previous.value) ? previous.value : null,
  });
  readonly otherPlayer = linkedSignal<number[], number | null>({
    source: () => this.otherTeams().flatMap(t => t.players.map(p => p.userID)),
    computation: (players, previous) => previous?.value && players.includes(previous.value) ? previous.value : null,
  });

  constructor() {
    this.store.teamID.use(this.teamID);
    this.store.seasonID.use(this.seasonID);
  }

  reload(): void {
    this.store.reload();
  }

  offer(): void {
    const playerUserID = this.player();
    const otherPlayerUserID = this.otherPlayer();
    if (playerUserID === null || otherPlayerUserID === null)
      return;
    this.offered.set(false);
    this.actions.offer(this.seasonID(), { playerUserID, otherPlayerUserID }, () => {
      this.player.set(null);
      this.otherPlayer.set(null);
      this.offered.set(true);
      this.reload();
    });
  }
}
