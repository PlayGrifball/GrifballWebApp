import { DatePipe } from '@angular/common';
import { ChangeDetectionStrategy, Component, inject, input, output, signal } from '@angular/core';
import { MatButtonModule } from '@angular/material/button';
import { MatFormFieldModule } from '@angular/material/form-field';
import { MatInputModule } from '@angular/material/input';
import { RouterLink } from '@angular/router';
import type { TradeDto, TradeStatus } from '@api/models';
import { TradeActionsStore } from './tradeActions.store';

const STATUS: Record<TradeStatus, string> = {
  Offered: 'Waiting for the other captain',
  Accepted: 'Waiting for a commissioner',
  Declined: 'Declined',
  Withdrawn: 'Withdrawn',
  Approved: 'Approved',
  Rejected: 'Rejected',
  CaptainChanged: 'Closed: a team has a new captain',
};

/**
 * Trades, each with what the viewer may do about it: the captain asked accepts or declines, the one who offered withdraws, and
 * staff (`isStaff`) approve or reject what both agreed to, but their own. Says `changed` after each, for the page to load them again.
 */
@Component({
  selector: 'app-trade-list',
  imports: [DatePipe, MatButtonModule, MatFormFieldModule, MatInputModule, RouterLink],
  templateUrl: './tradeList.component.html',
  styleUrl: './tradeList.component.scss',
  changeDetection: ChangeDetectionStrategy.OnPush,
  providers: [TradeActionsStore],
})
export class TradeListComponent {
  private readonly actions = inject(TradeActionsStore);

  readonly trades = input.required<TradeDto[]>();
  /** The viewer is staff: told why they can't decide a trade they are part of. */
  readonly isStaff = input(false);
  /** Name each trade's season: the list is of every season's. */
  readonly showSeason = input(false);
  readonly changed = output<void>();

  readonly busy = this.actions.busy;
  readonly error = this.actions.error;
  /** The trade last acted on: the error is shown with it. */
  readonly acted = signal<number | null>(null);

  statusLabel(status: TradeStatus): string {
    return STATUS[status];
  }

  /** When it last moved on: decided, else answered, else offered. */
  at(trade: TradeDto): string {
    return trade.decidedAt ?? trade.answeredAt ?? trade.offeredAt;
  }

  /** Staff's own trade: someone else on staff decides it. */
  ownTrade(trade: TradeDto): boolean {
    return this.isStaff() && trade.status === 'Accepted' && !trade.canDecide;
  }

  answer(trade: TradeDto, accept: boolean): void {
    this.acted.set(trade.tradeID);
    this.actions.answer(trade.tradeID, accept, () => this.changed.emit());
  }

  withdraw(trade: TradeDto): void {
    this.acted.set(trade.tradeID);
    this.actions.withdraw(trade.tradeID, () => this.changed.emit());
  }

  decide(trade: TradeDto, approve: boolean, notes: string): void {
    this.acted.set(trade.tradeID);
    this.actions.decide(trade.tradeID, approve, notes, () => this.changed.emit());
  }
}
