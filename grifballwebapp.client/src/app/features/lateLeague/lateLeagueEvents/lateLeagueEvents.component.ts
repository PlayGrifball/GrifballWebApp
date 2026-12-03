import { NgTemplateOutlet } from '@angular/common';
import { ChangeDetectionStrategy, Component, computed, inject } from '@angular/core';
import { MatButtonModule } from '@angular/material/button';
import { RouterLink } from '@angular/router';
import { AccountService } from '@core/auth/account.service';
import { LeagueTimePipe } from '@shared/leagueTime.pipe';
import { SkeletonComponent } from '@shared/skeleton/skeleton.component';
import { ranksBy } from '../lateLeagueEventText';
import { LateLeagueEventsStore } from './lateLeagueEvents.store';

/** The Late League page's events: the current ones, the upcoming ones and the past ones, each linking to its page; staff may make one. */
@Component({
  selector: 'app-late-league-events',
  imports: [LeagueTimePipe, NgTemplateOutlet, RouterLink, MatButtonModule, SkeletonComponent],
  templateUrl: './lateLeagueEvents.component.html',
  styleUrl: './lateLeagueEvents.component.scss',
  changeDetection: ChangeDetectionStrategy.OnPush,
  providers: [LateLeagueEventsStore],
})
export class LateLeagueEventsComponent {
  private readonly store = inject(LateLeagueEventsStore);
  private readonly account = inject(AccountService);

  readonly events = this.store.events;
  readonly firstLoad = this.store.firstLoad;
  readonly failed = this.store.failed;
  /** Commissioners and sysadmins make events. */
  readonly isStaff = computed(() => this.account.isEventOrganizer() || this.account.isSysAdmin());
  /** There are events to list. */
  readonly any = computed(() => {
    const events = this.events();
    return !!events && events.current.length + events.upcoming.length + events.past.length > 0;
  });
  readonly ranksBy = ranksBy;
}
