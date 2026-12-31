import { ChangeDetectionStrategy, Component, inject } from '@angular/core';
import { SkeletonComponent } from '@shared/skeleton/skeleton.component';
import { TradeListComponent } from '../tradeList/tradeList.component';
import { WaitingTradesStore } from './waitingTrades.store';

/** Staff's trades page: those both captains agreed to, to approve or reject. */
@Component({
  selector: 'app-waiting-trades',
  imports: [SkeletonComponent, TradeListComponent],
  templateUrl: './waitingTrades.component.html',
  changeDetection: ChangeDetectionStrategy.OnPush,
  providers: [WaitingTradesStore],
})
export class WaitingTradesComponent {
  readonly store = inject(WaitingTradesStore);
}
