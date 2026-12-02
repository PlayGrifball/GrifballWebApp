import { DatePipe } from '@angular/common';
import { ChangeDetectionStrategy, Component, computed, effect, inject, signal } from '@angular/core';
import { RouterLink } from '@angular/router';
import type { PlayerStrikeDto, QuickSearchPlayerDto, StrikeBanKind } from '@api/models';
import { SearchBoxComponent } from '@shared/searchBox/searchBox.component';
import { SkeletonComponent } from '@shared/skeleton/skeleton.component';
import { LateLeaguePlayerToolsStore, MAX_ADJUSTMENT, MAX_BAN_HOURS, MAX_REASON } from './lateLeaguePlayerTools.store';

/** What a strike's ban lasts, as the form has it. */
export type BanChoice = 'none' | 'hours' | 'days' | 'untilLifted';

/**
 * The staff's Late League player tools, on the Late League page: find a player, then see their strikes, give one (with a ban from
 * the queue of some hours or days, or until lifted, or none) and lift a ban early; and adjust their MMR with a reason, with the
 * history of adjustments.
 */
@Component({
  selector: 'app-late-league-player-tools',
  templateUrl: 'lateLeaguePlayerTools.component.html',
  styleUrl: 'lateLeaguePlayerTools.component.scss',
  imports: [RouterLink, DatePipe, SearchBoxComponent, SkeletonComponent],
  changeDetection: ChangeDetectionStrategy.OnPush,
  providers: [LateLeaguePlayerToolsStore],
})
export class LateLeaguePlayerToolsComponent {
  private readonly store = inject(LateLeaguePlayerToolsStore);

  readonly maxAdjustment = MAX_ADJUSTMENT;
  readonly maxReason = MAX_REASON;
  readonly player = this.store.player;
  readonly strikes = this.store.strikes;
  readonly adjustments = this.store.adjustments;
  readonly failed = this.store.failed;
  readonly busy = this.store.busy;
  readonly message = this.store.message;
  readonly candidates = this.store.candidates;

  /** What is typed to find a player. */
  readonly query = signal('');

  // The strike form
  readonly strikeReason = signal('');
  readonly banChoice = signal<BanChoice>('none');
  readonly banAmount = signal(1);
  /** The ban the form gives, in hours (null: none, or an amount out of range). */
  private readonly banHours = computed(() => {
    const hours = this.banChoice() === 'days' ? this.banAmount() * 24 : this.banAmount();
    return hours >= 1 && hours <= MAX_BAN_HOURS ? hours : null;
  });
  /** The strike form is complete: a reason, and an amount for a ban of a time. */
  readonly canGive = computed(() => this.strikeReason().trim().length > 0
    && (this.banChoice() === 'none' || this.banChoice() === 'untilLifted' || this.banHours() !== null));

  // The adjustment form
  readonly change = signal(0);
  readonly adjustReason = signal('');
  readonly canAdjust = computed(() => this.change() !== 0 && Math.abs(this.change()) <= MAX_ADJUSTMENT && this.adjustReason().trim().length > 0);

  constructor() {
    effect(() => this.store.find(this.query()));
  }

  pick(player: QuickSearchPlayerDto): void {
    this.store.pick(player);
    this.query.set('');
  }

  unpick(): void {
    this.store.unpick();
  }

  onText(target: { set(value: string): void }, event: Event): void {
    target.set((event.target as HTMLInputElement | HTMLTextAreaElement).value);
  }

  onBan(event: Event): void {
    this.banChoice.set((event.target as HTMLSelectElement).value as BanChoice);
  }

  onAmount(event: Event): void {
    const value = Number.parseInt((event.target as HTMLInputElement).value, 10);
    this.banAmount.set(Number.isNaN(value) ? 0 : value);
  }

  onChange(event: Event): void {
    const value = Number.parseInt((event.target as HTMLInputElement).value, 10);
    this.change.set(Number.isNaN(value) ? 0 : value);
  }

  give(event: Event): void {
    event.preventDefault();
    if (!this.canGive())
      return;
    const ban: StrikeBanKind = { none: 'None', hours: 'ForATime', days: 'ForATime', untilLifted: 'UntilLifted' }[this.banChoice()] as StrikeBanKind;
    this.store.give(this.strikeReason().trim(), ban, ban === 'ForATime' ? this.banHours() : null);
    this.strikeReason.set('');
    this.banChoice.set('none');
    this.banAmount.set(1);
  }

  lift(strike: PlayerStrikeDto): void {
    this.store.lift(strike);
  }

  adjust(event: Event): void {
    event.preventDefault();
    if (!this.canAdjust())
      return;
    this.store.adjust(this.change(), this.adjustReason().trim());
    this.change.set(0);
    this.adjustReason.set('');
  }

  /** What a strike's ban is, in words. */
  banOf(strike: PlayerStrikeDto): string {
    if (strike.banKind === 'None')
      return 'No ban';
    if (strike.liftedAt)
      return `Lifted by ${strike.liftedByName ?? 'staff'}`;
    if (strike.banKind === 'UntilLifted')
      return 'Banned until lifted';
    return strike.banInForce ? 'Banned' : 'Ban ended';
  }
}
