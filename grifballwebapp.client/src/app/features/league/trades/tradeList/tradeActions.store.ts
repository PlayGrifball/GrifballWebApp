import { inject, Injectable, signal } from '@angular/core';
import type { OfferTradeDto } from '@api/models';
import { TradesService } from '@api/services/trades.service';
import { errorText } from '@shared/errorText';
import { Observable } from 'rxjs';

/** What a captain or staff do to trades, one at a time, and why the server refused. One per list or form (the component provides it). */
@Injectable()
export class TradeActionsStore {
  private readonly api = inject(TradesService);

  private readonly _busy = signal(false);
  /** An action is on its way: the buttons wait for it. */
  readonly busy = this._busy.asReadonly();
  private readonly _error = signal<string | null>(null);
  /** Why the last action was refused. */
  readonly error = this._error.asReadonly();

  /** A captain offers one of their players for another team's; `done` once it is offered, as after each action here. */
  offer(seasonID: number, offer: OfferTradeDto, done: () => void): void {
    this.run(this.api.offerTrade({ seasonID, body: offer }), done);
  }

  answer(tradeID: number, accept: boolean, done: () => void): void {
    this.run(this.api.answerTrade({ tradeID, body: { accept } }), done);
  }

  withdraw(tradeID: number, done: () => void): void {
    this.run(this.api.withdrawTrade({ tradeID }), done);
  }

  decide(tradeID: number, approve: boolean, notes: string, done: () => void): void {
    this.run(this.api.decideTrade({ tradeID, body: { approve, notes: notes.trim() || null } }), done);
  }

  private run(action: Observable<unknown>, done: () => void): void {
    this._busy.set(true);
    this._error.set(null);
    action.subscribe({
      next: () => {
        this._busy.set(false);
        done();
      },
      error: error => {
        this._error.set(errorText(error, 'That could not be done. Try again.'));
        this._busy.set(false);
      },
    });
  }
}
