import { ChangeDetectionStrategy, Component, inject, input } from '@angular/core';
import { RouterLink } from '@angular/router';
import { AccountService } from '@core/auth/account.service';
import { SkeletonComponent } from '@shared/skeleton/skeleton.component';
import { TradeListComponent } from '../../trades/tradeList/tradeList.component';
import { SeasonTabsComponent } from '../seasonTabs/seasonTabs.component';
import { SeasonTradesStore } from './seasonTrades.store';

/** A season's trades: the approved ones to anyone, the rest to staff and the two teams' captains. */
@Component({
  selector: 'app-season-trades',
  imports: [RouterLink, SeasonTabsComponent, SkeletonComponent, TradeListComponent],
  templateUrl: './seasonTrades.component.html',
  changeDetection: ChangeDetectionStrategy.OnPush,
  providers: [SeasonTradesStore],
})
export class SeasonTradesComponent {
  readonly store = inject(SeasonTradesStore);
  readonly isStaff = inject(AccountService).isEventOrganizer;
  readonly seasonID = input.required<number>();

  constructor() {
    this.store.seasonID.use(this.seasonID);
  }
}
