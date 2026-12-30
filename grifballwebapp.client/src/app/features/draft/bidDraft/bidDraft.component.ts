import { isPlatformBrowser } from '@angular/common';
import { afterNextRender, ChangeDetectionStrategy, Component, computed, DestroyRef, effect, ElementRef, inject, Injector, input, linkedSignal, PLATFORM_ID, signal, untracked } from '@angular/core';
import { MatButtonModule } from '@angular/material/button';
import { MatFormFieldModule } from '@angular/material/form-field';
import { MatInputModule } from '@angular/material/input';
import { MatSelectModule } from '@angular/material/select';
import { RouterLink } from '@angular/router';
import type { BidDraftDto, BidPlayerDto, BidTeamDto } from '@api/models';
import { AccountService } from '@core/auth/account.service';
import { DraftHelperComponent } from '../draftHelper/draftHelper.component';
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
  imports: [DraftHelperComponent, MatButtonModule, MatFormFieldModule, MatInputModule, MatSelectModule, RouterLink],
  templateUrl: './bidDraft.component.html',
  styleUrl: './bidDraft.component.scss',
  changeDetection: ChangeDetectionStrategy.OnPush,
  // A finger or button is down anywhere: the cards stay where they are until it is up
  host: { '(document:pointerup)': 'touching.set(false)', '(document:pointercancel)': 'touching.set(false)' },
})
export class BidDraftComponent {
  private readonly store = inject(BidDraftStore);
  private readonly account = inject(AccountService);
  private readonly host = inject<ElementRef<HTMLElement>>(ElementRef);
  private readonly injector = inject(Injector);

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
  /** The players up for bids, or, of a draft paused, those with a bid on them: before the order and the search. */
  private readonly listed = computed(() => {
    const players = this.board().players.filter(p => !p.isCaptain);
    if (this.bidding())
      return players;
    return this.board().stage === 'Waiting' ? players.filter(p => p.highestBid !== null) : [];
  });
  /** The gamertag searched for. */
  readonly search = signal('');
  /** A finger or button is down on the list. */
  readonly touching = signal(false);
  /** Someone is at the board: touching it, in a bid's box, or at a question. Its cards stay where they are then. */
  private readonly busy = computed(() => this.touching() || this.held() !== null || this.typed().size > 0 || this.asking() !== null);
  /** The order the cards were last put in. */
  private order: number[] = [];
  /**
   * The players shown: the captain's own highest bids first, then the open bids by the time left, then the rest by name (staff and
   * visitors without the first group), those that match the search. Put in that order only while no one is at the board.
   */
  readonly players = computed(() => {
    const own = this.bidder()?.teamID ?? null;
    const group = (p: BidPlayerDto) => {
      if (p.highestBid === null)
        return 2;
      return p.teamID === own ? 0 : 1;
    };
    const endsAt = (p: BidPlayerDto) => p.endsAt === null ? Number.POSITIVE_INFINITY : new Date(p.endsAt).getTime();
    const ranked = [...this.listed()].sort((a, b) => group(a) - group(b) || endsAt(a) - endsAt(b) || a.name.localeCompare(b.name));
    let shown = ranked;
    if (this.busy() && this.order.length > 0) {
      const place = new Map(this.order.map((id, i) => [id, i]));
      // Those who came meanwhile go last, in the order they would have
      shown = [...ranked].sort((a, b) => (place.get(a.personID) ?? Number.MAX_SAFE_INTEGER) - (place.get(b.personID) ?? Number.MAX_SAFE_INTEGER));
    } else
      this.order = ranked.map(p => p.personID);
    const search = this.search().trim().toLowerCase();
    return search ? shown.filter(p => p.name.toLowerCase().includes(search)) : shown;
  });
  /** How many players are listed, before the search. */
  readonly listedCount = computed(() => this.listed().length);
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

  /** A short line of what the player has done in the league: their career, or that there is none yet. */
  statLine(player: BidPlayerDto): string {
    const career = this.store.careers().get(player.personID);
    if (!career)
      return 'No stats yet';
    const one = (n: number) => `${Number(n.toFixed(1))}`;
    const plural = (n: number, word: string) => `${n} ${word}${n === 1 ? '' : 's'}`;
    return [
      plural(career.seasons, 'season'), plural(career.games, 'game'),
      career.winPercent === null ? null : `${one(career.winPercent)}% won`,
      career.goalsPerGame === null ? null : `${one(career.goalsPerGame)} goals a game`,
      career.killsPerGame === null ? null : `${one(career.killsPerGame)} kills a game`,
      career.titles > 0 ? plural(career.titles, 'title') : null,
    ].filter(part => part !== null).join(' · ');
  }

  /** The draft helper reads again when a player is sold, not with each bid. */
  readonly helperKey = computed(() => this.board().teams.map(t => `${t.teamID}:${t.spent}`).join(','));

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
    if (this.sentFromTheQuestion?.personID === player.personID)
      this.held.set(this.sentFromTheQuestion);
    else if (this.held()?.personID !== player.personID)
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

  /** The bid typed: asked about before it is sent ("Bid 120 on Ace?"), with what is left afterwards. */
  bid(player: BidPlayerDto): void {
    const team = this.bidder();
    const amount = this.amount(player);
    if (!team || amount === null || this.cannotBid(player))
      return;
    this.asking.set({ personID: player.personID, amount, captainID: team.captainID });
    this.focusAfterRender(`.question[data-player="${player.personID}"] .yes`);
  }

  /** The question's answer is yes: the bid goes, if it still can. */
  confirm(): void {
    const question = this.question();
    if (!question || question.problem)
      return;
    const { player, amount } = question;
    this.asking.set(null);
    this.store.bid(player.personID, amount, question.captainID);
    this.forget(player, amount);
    // The question's button goes with its focus, which lets the number go: it is the box, got focus again, that holds it
    const sent = { personID: player.personID, amount, sent: true, seen: player.highestBid };
    this.sentFromTheQuestion = sent;
    afterNextRender(() => {
      this.host.nativeElement.querySelector<HTMLElement>(`input[data-player="${player.personID}"]`)?.focus();
      this.sentFromTheQuestion = null;
    }, { injector: this.injector });
  }

  /** The bid just sent from a question, for the box to hold when it has the focus back. */
  private sentFromTheQuestion: { personID: number, amount: number, sent: boolean, seen: number | null } | null = null;

  /** The question's answer is no: the number stays in the box. */
  cancel(): void {
    const player = this.asking()?.personID;
    this.asking.set(null);
    if (player !== undefined)
      this.focusAfterRender(`input[data-player="${player}"]`);
  }

  private focusAfterRender(selector: string): void {
    afterNextRender(() => this.host.nativeElement.querySelector<HTMLElement>(selector)?.focus(), { injector: this.injector });
  }

  /** What a viewer who bids is asked, kept in line with the board: it says so when the bid can't be made any more. */
  readonly question = computed(() => {
    const asking = this.asking();
    if (!asking)
      return null;
    const board = this.board();
    const player = board.players.find(p => p.personID === asking.personID);
    const team = board.teams.find(t => t.captainID === asking.captainID);
    if (!player || !team)
      return null;
    return { ...asking, player, team, left: team.left - asking.amount, problem: this.problemWith(player, team, asking.amount) };
  });

  private problemWith(player: BidPlayerDto, team: BidTeamDto, amount: number): string {
    if (!this.bidding())
      return 'The bidding is paused.';
    if (player.teamID === team.teamID)
      return `${team.teamName} leads on ${player.name} now.`;
    if (team.placesLeft === 0)
      return `${team.teamName} has no place left.`;
    if (amount < player.lowestBid)
      return `${player.name} is at ${player.highestBid} now: the lowest bid is ${player.lowestBid}.`;
    if (amount > team.highestNextBid)
      return `${team.teamName} can bid ${team.highestNextBid} at most now.`;
    return '';
  }

  private readonly asking = signal<{ personID: number, amount: number, captainID: number } | null>(null);

  /** The leads the viewer's team has, to tell when one is lost, and the notices of the ones lost. */
  private readonly watch = linkedSignal<BidDraftDto, { team: number | null, leading: ReadonlySet<number>, lost: { personID: number, name: string }[] }>({
    source: () => this.board(),
    computation: (board, previous) => {
      const team = untracked(() => this.bidder())?.teamID ?? null;
      const leading = new Set(team === null ? [] : board.players.filter(p => p.teamID === team && p.highestBid !== null).map(p => p.personID));
      const before = previous?.value;
      if (!before || before.team !== team)
        return { team, leading, lost: [] };
      // A lead lost to another team's higher bid: one notice, until it is dismissed or the team leads again
      const lost = before.lost.filter(l => !leading.has(l.personID) && board.players.some(p => p.personID === l.personID && p.highestBid !== null));
      for (const personID of before.leading) {
        const player = board.players.find(p => p.personID === personID);
        if (player && player.highestBid !== null && player.teamID !== team && !lost.some(l => l.personID === personID))
          lost.push({ personID, name: player.name });
      }
      return { team, leading, lost };
    },
  });

  /** The notices of the leads lost, with the player as they are now. */
  readonly outbid = computed(() => this.watch().lost.flatMap(l => {
    const player = this.board().players.find(p => p.personID === l.personID);
    return player ? [player] : [];
  }));

  dismiss(player: BidPlayerDto): void {
    this.watch.update(w => ({ ...w, lost: w.lost.filter(l => l.personID !== player.personID) }));
  }

  /** From a notice to the player's card. */
  goTo(player: BidPlayerDto): void {
    this.search.set('');
    this.focusAfterRender(`#player-${player.personID} a`);
    afterNextRender(() => this.host.nativeElement.querySelector(`#player-${player.personID}`)?.scrollIntoView?.({ block: 'center' }), { injector: this.injector });
  }

  findPlayer(event: Event): void {
    this.search.set((event.target as HTMLInputElement).value);
  }

  /** What staff are told before the captains are locked: the numbers that don't fit, and that they can lock all the same. */
  readonly beforeLocking = computed(() => {
    const board = this.board();
    if (board.stage !== 'Waiting')
      return [];
    const places = board.teams.reduce((sum, t) => sum + t.placesLeft, 0);
    const players = board.players.filter(p => !p.isCaptain).length;
    const noValue = board.players.filter(p => p.isCaptain && p.value === null).length;
    const lines: string[] = [];
    if (board.teams.length === 0)
      lines.push('There are no captains yet.');
    else if (players < places)
      lines.push(`${players} ${players === 1 ? 'player' : 'players'} for ${places} ${places === 1 ? 'place' : 'places'}.`);
    if (noValue > 0)
      lines.push(`${noValue} ${noValue === 1 ? 'captain has' : 'captains have'} no value.`);
    return lines;
  });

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
