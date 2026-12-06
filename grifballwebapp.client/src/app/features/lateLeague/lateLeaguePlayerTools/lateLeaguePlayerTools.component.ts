import { DatePipe } from '@angular/common';
import { ChangeDetectionStrategy, Component, computed, effect, inject, signal } from '@angular/core';
import { toSignal } from '@angular/core/rxjs-interop';
import { AbstractControl, FormControl, FormGroup, ReactiveFormsModule, ValidationErrors, Validators } from '@angular/forms';
import { MatFormFieldModule } from '@angular/material/form-field';
import { MatSelectModule } from '@angular/material/select';
import { RouterLink } from '@angular/router';
import type { PlayerStrikeDto, QuickSearchPlayerDto, StrikeBanKind } from '@api/models';
import { SearchBoxComponent } from '@shared/searchBox/searchBox.component';
import { SkeletonComponent } from '@shared/skeleton/skeleton.component';
import { LateLeaguePlayerToolsStore, MAX_ADJUSTMENT, MAX_BAN_DAYS, MAX_BAN_HOURS, MAX_REASON } from './lateLeaguePlayerTools.store';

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
  imports: [ReactiveFormsModule, RouterLink, DatePipe, MatFormFieldModule, MatSelectModule, SearchBoxComponent, SkeletonComponent],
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

  /** The strike form: a reason, and an amount for a ban of hours or days (1 to a year). */
  readonly strikeForm = new FormGroup({
    reason: new FormControl('', { nonNullable: true, validators: [Validators.required, Validators.maxLength(MAX_REASON), notBlank] }),
    ban: new FormControl<BanChoice>('none', { nonNullable: true }),
    amount: new FormControl<number | null>(1),
  }, { validators: banAmountInRange });
  private readonly banChoice = toSignal(this.strikeForm.controls.ban.valueChanges, { initialValue: this.strikeForm.controls.ban.value });
  /** Whether the ban is for hours or days, so asks for an amount. */
  readonly asksAmount = computed(() => this.banChoice() === 'hours' || this.banChoice() === 'days');
  /** The most the amount can be: a year, in the unit chosen. */
  readonly maxAmount = computed(() => this.banChoice() === 'days' ? MAX_BAN_DAYS : MAX_BAN_HOURS);

  /** The adjustment form: a change that is not 0, at most the most one adjustment moves, and a reason. */
  readonly adjustForm = new FormGroup({
    change: new FormControl<number | null>(0, [Validators.required, Validators.min(-MAX_ADJUSTMENT), Validators.max(MAX_ADJUSTMENT), notZero]),
    reason: new FormControl('', { nonNullable: true, validators: [Validators.required, Validators.maxLength(MAX_REASON), notBlank] }),
  });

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

  /** Gives the strike; the form is cleared once it is saved, so a refusal can be tried again. */
  give(): void {
    if (this.strikeForm.invalid)
      return;
    const { reason, ban: choice, amount } = this.strikeForm.getRawValue();
    const ban: StrikeBanKind = { none: 'None', hours: 'ForATime', days: 'ForATime', untilLifted: 'UntilLifted' }[choice] as StrikeBanKind;
    const hours = choice === 'days' ? (amount ?? 0) * 24 : amount;
    this.store.give(reason.trim(), ban, ban === 'ForATime' ? hours : null,
      () => this.strikeForm.reset({ reason: '', ban: 'none', amount: 1 }));
  }

  lift(strike: PlayerStrikeDto): void {
    this.store.lift(strike);
  }

  /** Adjusts the MMR; the form is cleared once it is saved, so a refusal can be tried again. */
  adjust(): void {
    if (this.adjustForm.invalid)
      return;
    const { change, reason } = this.adjustForm.getRawValue();
    if (change === null)
      return;
    this.store.adjust(change, reason.trim(), () => this.adjustForm.reset({ change: 0, reason: '' }));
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

/** A reason of only spaces is no reason. */
function notBlank(control: AbstractControl<string>): ValidationErrors | null {
  return control.value.trim().length === 0 ? { blank: true } : null;
}

/** An adjustment of 0 moves nothing. */
function notZero(control: AbstractControl<number | null>): ValidationErrors | null {
  return control.value === 0 ? { zero: true } : null;
}

/** A ban of hours or days needs a whole amount from 1 to a year. */
function banAmountInRange(group: AbstractControl): ValidationErrors | null {
  const { ban, amount } = group.getRawValue() as { ban: BanChoice; amount: number | null };
  if (ban !== 'hours' && ban !== 'days')
    return null;
  const max = ban === 'days' ? MAX_BAN_DAYS : MAX_BAN_HOURS;
  return amount !== null && Number.isInteger(amount) && amount >= 1 && amount <= max ? null : { banAmount: true };
}
