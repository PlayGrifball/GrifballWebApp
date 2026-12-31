import { ChangeDetectionStrategy, Component, computed, effect, inject, input, signal, untracked } from '@angular/core';
import { MatButtonModule } from '@angular/material/button';
import type { BidDraftDto, BidPlayerDto, BidTeamDto } from '@api/models';
import { BidDraftStore } from '../bidDraft/bidDraft.store';

/** The number in a box; null: it is empty. */
const typedIn = (event: Event): number | null => {
  const number = (event.target as HTMLInputElement).valueAsNumber;
  return Number.isFinite(number) ? number : null;
};

/** What was typed, less what was saved of it: a number typed over since stays. */
const without = (typed: ReadonlyMap<number, number | null>, saved: ReadonlyMap<number, number | null>): ReadonlyMap<number, number | null> =>
  new Map([...typed].filter(([id, value]) => !saved.has(id) || saved.get(id) !== value));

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
  /** The money to save: only of teams still on the board (one may have been taken apart since). */
  private readonly moneyToSave = computed(() => this.board().teams.filter(t => this.typedMoney().has(t.teamID))
    .map(({ teamID }) => ({ teamID, money: this.typedMoney().get(teamID) ?? null })));
  readonly moneyChanged = computed(() => this.moneyToSave().length > 0);
  /** The same for the players' values, by player. */
  private readonly typedValues = signal<ReadonlyMap<number, number | null>>(new Map());
  /** The values to save: only of players still on the board, and no price filled in over a value someone else set meanwhile. */
  private readonly valuesToSave = computed(() => this.board().players.filter(p => this.typedValues().has(p.personID) && !this.overtaken(p))
    .map(({ personID }) => ({ personID, value: this.typedValues().get(personID) ?? null })));
  readonly valuesChanged = computed(() => this.valuesToSave().length > 0);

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

  /** The empty boxes get half of what was paid for the player in the last bid draft, to look at before they are saved. */
  fill(): void {
    this.store.loadLast(last => {
      const empty = new Set(this.board().players.filter(p => this.value(p) === null).map(p => p.personID));
      const prices = (last?.prices ?? []).filter(p => empty.has(p.personID));
      this.typedValues.update(typed => new Map([...typed, ...prices.map(p => [p.personID, p.value] as const)]));
      this.filled.update(filled => new Set([...filled, ...prices.map(p => p.personID)]));
      this.fillNote.set(prices.length > 0
        ? `${prices.length} filled in with half of what was paid in ${last?.seasonName}. Check them, then save.`
        : `No player without a value was bought in ${last?.seasonName ?? 'an earlier bid draft'}.`);
    });
  }

  /** What was paid for each player in the last bid draft, shown beside a value filled in from it. */
  private readonly paid = computed(() => new Map(this.last()?.prices.map(p => [p.personID, p.price])));

  paidThen(player: BidPlayerDto): number | undefined {
    return this.paid().get(player.personID);
  }

  /** The player's box has a value from the last bid draft, not saved yet. */
  isFilled(player: BidPlayerDto): boolean {
    return this.filled().has(player.personID) && player.value === null;
  }

  /** The value filled in for the player: someone else gave them a value meanwhile, which stays. */
  private overtaken(player: BidPlayerDto): boolean {
    return this.filled().has(player.personID) && player.value !== null;
  }

  /** A team's money as staff typed it, else as it is saved; null: an empty box, the season's amount. */
  money(team: BidTeamDto): number | null {
    const typed = this.typedMoney().get(team.teamID);
    return typed === undefined ? team.typedMoney : typed;
  }

  typeMoney(team: BidTeamDto, event: Event): void {
    this.typedMoney.update(typed => new Map(typed).set(team.teamID, typedIn(event)));
  }

  /** Saves the money typed. What was typed for a team off the board, or while it was being saved, stays. */
  saveMoney(): void {
    const money = this.moneyToSave();
    this.store.setMoney(money, () => this.typedMoney.update(typed => without(typed, new Map(money.map(m => [m.teamID, m.money])))));
  }

  /** The money is right for the new captain: the amount the team has already says so. */
  keep(team: BidTeamDto): void {
    this.store.setMoney([{ teamID: team.teamID, money: team.typedMoney }], () => undefined);
  }

  /** A player's value as staff typed it, else as it is saved. */
  value(player: BidPlayerDto): number | null {
    const typed = this.typedValues().get(player.personID);
    return typed === undefined || this.overtaken(player) ? player.value : typed;
  }

  typeValue(player: BidPlayerDto, event: Event): void {
    this.typedValues.update(typed => new Map(typed).set(player.personID, typedIn(event)));
    this.filled.update(filled => new Set([...filled].filter(id => id !== player.personID)));
  }

  /** Saves the values typed and filled in. What was typed for a player off the board, or while it was being saved, stays. */
  saveValues(): void {
    const values = this.valuesToSave();
    this.store.setValues(values, () => {
      const saved = new Map(values.map(v => [v.personID, v.value]));
      this.typedValues.update(typed => without(typed, saved));
      this.filled.update(filled => new Set([...filled].filter(id => this.typedValues().has(id))));
      this.fillNote.set('');
    });
  }
}
