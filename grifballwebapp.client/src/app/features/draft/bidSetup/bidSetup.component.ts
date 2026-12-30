import { ChangeDetectionStrategy, Component, computed, inject, input, signal } from '@angular/core';
import { MatButtonModule } from '@angular/material/button';
import type { BidDraftDto, BidPlayerDto, BidTeamDto } from '@api/models';
import { BidDraftStore } from '../bidDraft/bidDraft.store';

/** The number in a box; null: it is empty. */
const typedIn = (event: Event): number | null => {
  const number = (event.target as HTMLInputElement).valueAsNumber;
  return Number.isFinite(number) ? number : null;
};

/**
 * What staff set for a bid draft before the captains are locked: each team's money and what the players are worth, with what to
 * check first. Once they are locked, only the money of a team whose captain changed, to check.
 */
@Component({
  selector: 'app-bid-setup',
  imports: [MatButtonModule],
  templateUrl: './bidSetup.component.html',
  styleUrl: './bidSetup.component.scss',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class BidSetupComponent {
  private readonly store = inject(BidDraftStore);

  readonly board = input.required<BidDraftDto>();
  readonly rules = computed(() => this.board().settings);
  /** The captains aren't locked: money and values can change. */
  readonly waiting = computed(() => this.board().stage === 'Waiting');
  /** The teams whose captain changed since their money was set. */
  readonly toCheck = computed(() => this.board().teams.filter(t => t.checkMoney));

  /** What staff typed for the teams' money, by team, over what is saved; null: they emptied the box. */
  private readonly typedMoney = signal<ReadonlyMap<number, number | null>>(new Map());
  readonly moneyChanged = computed(() => this.typedMoney().size > 0);
  /** The same for the players' values, by player. */
  private readonly typedValues = signal<ReadonlyMap<number, number | null>>(new Map());
  readonly valuesChanged = computed(() => this.typedValues().size > 0);

  /** A team's money as staff typed it, else what it has. */
  money(team: BidTeamDto): number | null {
    const typed = this.typedMoney().get(team.teamID);
    return typed === undefined ? team.budget : typed;
  }

  typeMoney(team: BidTeamDto, event: Event): void {
    this.typedMoney.update(typed => new Map(typed).set(team.teamID, typedIn(event)));
  }

  saveMoney(): void {
    const money = [...this.typedMoney()].map(([teamID, amount]) => ({ teamID, money: amount }));
    this.store.setMoney(money, () => this.typedMoney.set(new Map()));
  }

  /** The money is right for the new captain: the amount the team has already says so. */
  keep(team: BidTeamDto): void {
    this.store.setMoney([{ teamID: team.teamID, money: team.typedMoney }], () => undefined);
  }

  /** A player's value as staff typed it, else as it is saved. */
  value(player: BidPlayerDto): number | null {
    const typed = this.typedValues().get(player.personID);
    return typed === undefined ? player.value : typed;
  }

  typeValue(player: BidPlayerDto, event: Event): void {
    this.typedValues.update(typed => new Map(typed).set(player.personID, typedIn(event)));
  }

  saveValues(): void {
    const values = [...this.typedValues()].map(([personID, value]) => ({ personID, value }));
    this.store.setValues(values, () => this.typedValues.set(new Map()));
  }
}
