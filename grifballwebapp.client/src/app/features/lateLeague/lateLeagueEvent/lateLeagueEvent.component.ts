import { ChangeDetectionStrategy, Component, computed, inject, input } from '@angular/core';
import { MatButtonModule } from '@angular/material/button';
import { Router, RouterLink } from '@angular/router';
import { AccountService } from '@core/auth/account.service';
import { LeagueTimePipe } from '@shared/leagueTime.pipe';
import { SkeletonComponent } from '@shared/skeleton/skeleton.component';
import { formatValue, metricLabel, minGamesText, ranksBy } from '../lateLeagueEventText';
import { LateLeagueEventStore } from './lateLeagueEvent.store';

/** A Late League event: what it ranks by and when, its standings (the players below its minimum games after the ranked ones), and for staff its edit and delete. */
@Component({
  selector: 'app-late-league-event',
  imports: [LeagueTimePipe, RouterLink, MatButtonModule, SkeletonComponent],
  templateUrl: './lateLeagueEvent.component.html',
  styleUrl: './lateLeagueEvent.component.scss',
  changeDetection: ChangeDetectionStrategy.OnPush,
  providers: [LateLeagueEventStore],
})
export class LateLeagueEventComponent {
  private readonly store = inject(LateLeagueEventStore);
  private readonly account = inject(AccountService);
  private readonly router = inject(Router);

  /** The route's event. */
  readonly eventID = input.required<string>();

  readonly detail = this.store.detail;
  readonly firstLoad = this.store.firstLoad;
  readonly failed = this.store.failed;
  readonly missing = this.store.missing;
  readonly busy = this.store.busy;
  readonly error = this.store.error;
  /** Commissioners and sysadmins change and delete events. */
  readonly isStaff = computed(() => this.account.isEventOrganizer() || this.account.isSysAdmin());
  /** Some players are below the minimum games, listed after the ranked ones. */
  readonly anyUnranked = computed(() => this.detail()?.standings.some(s => s.rank === null) ?? false);

  readonly ranksBy = ranksBy;
  readonly metricLabel = metricLabel;
  readonly minGamesText = minGamesText;
  readonly formatValue = formatValue;

  constructor() {
    this.store.lateLeagueEventID.use(computed(() => Number(this.eventID())));
  }

  /** Deletes the event, once asked to be sure, and goes back to Late League. */
  delete(lateLeagueEventID: number, name: string): void {
    if (!window.confirm(`Delete "${name}"? This can't be undone.`))
      return;
    this.store.delete(lateLeagueEventID, () => void this.router.navigate(['/late-league']));
  }
}
