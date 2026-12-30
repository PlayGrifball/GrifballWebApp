import { ChangeDetectionStrategy, Component, computed, effect, inject, input, signal, untracked } from '@angular/core';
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

  constructor() {
    // Only staff see this, and only they may read it
    effect(() => {
      if (this.waiting() && this.store.last() === undefined)
        untracked(() => this.store.loadLast());
    });
  }

  /** The league's last bid draft; null: there was none, undefined: not read yet. */
  readonly last = this.store.last;
  /** What each captain had to spend then. */
  private readonly lastMoney = computed(() => new Map(this.last()?.money.map(m => [m.captainID, m.money])));
  /** The players whose box was filled in from it, by player: not saved over a value set meanwhile. */
  private readonly filled = signal<ReadonlySet<number>>(new Set());
  /** What filling the empty boxes did; empty: they weren't. */
  readonly fillNote = signal('');

  /** A captain's money in the last bid draft, as a hint; undefined: they captained no team. */
  moneyThen(team: BidTeamDto): number | undefined {
    return this.lastMoney().get(team.captainID);
  }

  /** The empty boxes get what was paid for the player in the last bid draft, to look at before they are saved. */
  fill(): void {
    this.store.loadLast(last => {
      const empty = new Set(this.board().players.filter(p => this.value(p) === null).map(p => p.personID));
      const prices = (last?.prices ?? []).filter(p => empty.has(p.personID));
      this.typedValues.update(typed => new Map([...typed, ...prices.map(p => [p.personID, p.price] as const)]));
      this.filled.update(filled => new Set([...filled, ...prices.map(p => p.personID)]));
      this.fillNote.set(prices.length > 0
        ? `${prices.length} filled in with what was paid in ${last?.seasonName}. Check them, then save.`
        : `No player without a value was bought in ${last?.seasonName ?? 'an earlier bid draft'}.`);
    });
  }

  /** The player's box has a price of the last bid draft, not saved yet. */
  isFilled(player: BidPlayerDto): boolean {
    return this.filled().has(player.personID);
  }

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
    this.filled.update(filled => new Set([...filled].filter(id => id !== player.personID)));
  }

  saveValues(): void {
    // A price filled in never goes over a value someone else set meanwhile
    const set = new Set(this.board().players.filter(p => p.value !== null).map(p => p.personID));
    const values = [...this.typedValues()].filter(([personID]) => !(this.filled().has(personID) && set.has(personID)))
      .map(([personID, value]) => ({ personID, value }));
    this.store.setValues(values, () => {
      this.typedValues.set(new Map());
      this.filled.set(new Set());
      this.fillNote.set('');
    });
  }
}
