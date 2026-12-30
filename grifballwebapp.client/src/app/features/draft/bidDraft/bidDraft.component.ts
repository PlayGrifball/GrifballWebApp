import { isPlatformBrowser } from '@angular/common';
import { ChangeDetectionStrategy, Component, computed, DestroyRef, effect, inject, input, linkedSignal, PLATFORM_ID, signal, untracked } from '@angular/core';
import { MatButtonModule } from '@angular/material/button';
import { MatFormFieldModule } from '@angular/material/form-field';
import { MatSelectModule } from '@angular/material/select';
import { RouterLink } from '@angular/router';
import type { BidDraftDto, BidPlayerDto } from '@api/models';
import { AccountService } from '@core/auth/account.service';
import { BidDraftStore } from './bidDraft.store';

/** The time left as minutes and seconds ("1:05"), or hours too. */
export function timeLeft(ms: number): string {
  const seconds = Math.max(0, Math.ceil(ms / 1000));
  const two = (n: number) => `${n}`.padStart(2, '0');
  const hours = Math.floor(seconds / 3600);
  const minutes = Math.floor(seconds / 60) % 60;
  return hours > 0 ? `${hours}:${two(minutes)}:${two(seconds % 60)}` : `${minutes}:${two(seconds % 60)}`;
}

/**
 * The players of a bid draft: each one's highest bid and how long it has to stand, with a bid to make for a captain, or by
 * staff for any. Before the draft starts, staff set what the players and captains are worth here.
 */
@Component({
  selector: 'app-bid-draft',
  imports: [MatButtonModule, MatFormFieldModule, MatSelectModule, RouterLink],
  templateUrl: './bidDraft.component.html',
  styleUrl: './bidDraft.component.scss',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class BidDraftComponent {
  private readonly store = inject(BidDraftStore);
  private readonly account = inject(AccountService);

  /** The bid draft shown: the store's, once there is one. */
  readonly board = input.required<BidDraftDto>();

  readonly isStaff = this.account.isEventOrganizer;
  readonly rules = computed(() => this.board().settings);
  /** How long a bid stands, in words ("5 minutes"). */
  readonly bidTime = computed(() => {
    const seconds = this.rules().bidSeconds;
    if (seconds % 60 > 0)
      return `${seconds} seconds`;
    return seconds === 60 ? '1 minute' : `${seconds / 60} minutes`;
  });
  readonly bidding = computed(() => this.board().stage === 'Bidding');
  /** The players listed: those up for bids, or, of a draft paused, those with a bid on them. */
  readonly players = computed(() => {
    const players = this.board().players.filter(p => !p.isCaptain);
    if (this.bidding())
      return players;
    return this.board().stage === 'Waiting' ? players.filter(p => p.highestBid !== null) : [];
  });
  readonly teams = this.store.teams;

  /** The viewer's own team, when they are a captain. */
  private readonly ownTeam = computed(() => this.board().teams.find(t => t.captainID === this.account.personID()));
  /** Staff's choice of the captain they bid for; else their own team, if they have one. */
  readonly chosenCaptain = linkedSignal<number | undefined, number | null>({
    source: () => this.ownTeam()?.captainID,
    computation: (own, previous) => previous?.value ?? own ?? null,
  });
  /** The team the viewer's bids are for; none for someone who can't bid. */
  readonly bidder = computed(() => this.isStaff()
    ? this.board().teams.find(t => t.captainID === this.chosenCaptain())
    : this.ownTeam());

  /** What the viewer typed for each player, until their bid is made; null: they emptied the box. */
  private readonly typed = signal<ReadonlyMap<number, number | null>>(new Map());
  /**
   * The player whose bid the viewer is at (its box or its button), and the number it had when they came to it. Once their bid is
   * `sent`, the number waits for its answer: a board where the player's highest bid is no longer `seen` (what it was when the
   * bid went out) gives the number to hold from then on, a board about other players does not.
   */
  private readonly held = linkedSignal<BidDraftDto, { personID: number, amount: number, sent: boolean, seen: number | null } | null>({
    source: () => this.board(),
    computation: (board, previous) => {
      const held = previous?.value;
      const player = held && board.players.find(p => p.personID === held.personID);
      // No box any more (they lead on the player, or can't bid): they are not at it
      if (!player || untracked(() => this.cannotBid(player)))
        return null;
      return held.sent && player.highestBid !== held.seen ? { ...held, amount: player.lowestBid, sent: false } : held;
    },
  });

  /** This browser's time, each second while a bid is open. */
  private readonly now = signal(Date.now());
  private readonly hasOpenBids = computed(() => this.board().players.some(p => p.endsAt !== null));

  /** What staff typed for the values, over the ones saved. */
  private readonly values = signal<ReadonlyMap<number, number | null>>(new Map());
  readonly valuesChanged = computed(() => this.values().size > 0);

  constructor() {
    if (isPlatformBrowser(inject(PLATFORM_ID))) {
      let timer: ReturnType<typeof setInterval> | undefined;
      effect(() => {
        clearInterval(timer);
        if (!this.hasOpenBids())
          return;
        // The first bid in a while: from the time it is now, not when the last one ended
        this.now.set(Date.now());
        timer = setInterval(() => this.now.set(Date.now()), 1000);
      });
      inject(DestroyRef).onDestroy(() => clearInterval(timer));
    }
  }

  /** How long the player's highest bid still has to stand. */
  left(player: BidPlayerDto): string {
    if (player.highestBid === null)
      return '';
    if (player.endsAt === null)
      return 'Paused';
    const ms = new Date(player.endsAt).getTime() - this.now() - this.store.clockAhead();
    return ms > 0 ? timeLeft(ms) : 'Time is up';
  }

  /**
   * The bid to make on a player: just what was typed, null for an emptied box. Nothing typed: the lowest they take, which stays as
   * it was while the viewer is at it, whoever bids meanwhile.
   */
  amount(player: BidPlayerDto): number | null {
    const typed = this.typed().get(player.personID);
    if (typed !== undefined)
      return typed;
    const held = this.held();
    return held?.personID === player.personID ? held.amount : player.lowestBid;
  }

  type(player: BidPlayerDto, event: Event): void {
    const amount = (event.target as HTMLInputElement).valueAsNumber;
    this.typed.update(typed => new Map(typed).set(player.personID, Number.isFinite(amount) ? amount : null));
  }

  /** The viewer came to a player's bid (from its box to its button is no news). */
  hold(player: BidPlayerDto): void {
    if (this.held()?.personID !== player.personID)
      this.held.set({ personID: player.personID, amount: player.lowestBid, sent: false, seen: null });
  }

  /** They left it: the number follows the bids again, unless one was typed. */
  letGo(event: FocusEvent): void {
    if (!(event.currentTarget as HTMLElement).contains(event.relatedTarget as Node | null))
      this.held.set(null);
  }

  /** What was typed for a player goes: their bid of `amount` is sent. It stays in the box they are still at until the answer: a board where this player's highest bid changed. */
  private forget(player: BidPlayerDto, amount: number): void {
    this.typed.update(typed => new Map([...typed].filter(([personID]) => personID !== player.personID)));
    this.held.update(held => held?.personID === player.personID ? { ...held, amount, sent: true, seen: player.highestBid } : held);
  }

  /** Why the viewer's team can't bid on the player now; empty: it can. */
  cannotBid(player: BidPlayerDto): string {
    const team = this.bidder();
    if (!team)
      return 'Choose a captain';
    if (player.teamID === team.teamID)
      return 'Highest bid';
    if (team.placesLeft === 0)
      return 'No place left';
    if (player.lowestBid > team.highestNextBid)
      return 'Not enough money';
    return '';
  }

  bid(player: BidPlayerDto): void {
    const team = this.bidder();
    const amount = this.amount(player);
    if (!team || amount === null || this.cannotBid(player))
      return;
    this.store.bid(player.personID, amount, team.captainID);
    this.forget(player, amount);
  }

  removeBid(player: BidPlayerDto): void {
    this.store.removeBid(player.personID);
  }

  /** A player's value as staff typed it, else as it is saved. */
  value(player: BidPlayerDto): number | null {
    const typed = this.values().get(player.personID);
    return typed === undefined ? player.value : typed;
  }

  typeValue(player: BidPlayerDto, event: Event): void {
    const value = (event.target as HTMLInputElement).valueAsNumber;
    this.values.update(values => new Map(values).set(player.personID, Number.isFinite(value) ? value : null));
  }

  saveValues(): void {
    const values = [...this.values()].map(([personID, value]) => ({ personID, value }));
    this.store.setValues(values, () => this.values.set(new Map()));
  }
}
