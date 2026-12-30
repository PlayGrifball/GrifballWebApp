import { DatePipe, NgTemplateOutlet } from '@angular/common';
import { ChangeDetectionStrategy, Component, computed, inject, input, numberAttribute } from '@angular/core';
import { RouterLink } from '@angular/router';
import { MatDialog } from '@angular/material/dialog';
import type { SignupResponseDto, StaffSignupResultDto } from '@api/models';
import { AccountService } from '@core/auth/account.service';
import { MatTableModule } from '@angular/material/table';
import { SeasonTabsComponent } from '../season/seasonTabs/seasonTabs.component';
import { DataNoticeComponent } from '@shared/dataNotice/dataNotice.component';
import { SkeletonComponent } from '@shared/skeleton/skeleton.component';
import { ChartComponent } from '@shared/charts/chart.component';
import { plural } from '@shared/pageMeta';
import { availability, availabilityOption, cumulativeByDay, describeAvailability, signupsOverTimeOption } from './signupsCharts';
import { missing } from '../season/seasonSummary';
import { SignupsStore } from './signups.store';
import { StaffSignupDialogComponent, type StaffSignupDialogData } from './staffSignup/staffSignupDialog.component';
import { StaffWithdrawDialogComponent, type StaffWithdrawDialogData, type StaffWithdrawal } from './staffSignup/staffWithdrawDialog.component';

const BASE_COLUMNS = ['personName', 'timestamp', 'teamName', 'willCaptain', 'requiresAssistanceDrafting'];

@Component({
    selector: 'app-signups',
    imports: [
        MatTableModule,
        SeasonTabsComponent,
        DataNoticeComponent,
        SkeletonComponent,
        RouterLink,
        DatePipe,
        NgTemplateOutlet,
        ChartComponent,
    ],
    templateUrl: './signups.component.html',
    styleUrl: './signups.component.scss',
    changeDetection: ChangeDetectionStrategy.OnPush,
    providers: [SignupsStore],
})
export class SignupsComponent {
  private readonly store = inject(SignupsStore);

  readonly signUps = this.store.signUps;
  readonly firstLoad = this.store.firstLoad;
  readonly failed = this.store.failed;
  readonly summary = this.store.summary;
  /** A backfilled or ended season without signups: the page says so instead of an empty table. */
  readonly noSignups = computed(() => missing(this.summary(), s => s.signupCount));
  /** When the signups can play, a count per day and time, for the heatmap. */
  readonly availability = computed(() => availability(this.signUps()));
  readonly availabilityChart = computed(() => availabilityOption(this.availability(), this.signUps().length));
  readonly availabilityLabel = computed(() => describeAvailability(this.availability(), this.signUps().length));
  /** Signups coming in day by day, for the chart over time. */
  readonly overTime = computed(() => cumulativeByDay(this.signUps().map(s => s.timestamp)));
  /** The season before's signups day by day, when there is one. */
  private readonly previousOverTime = computed(() => {
    const previous = this.store.previous();
    return previous ? cumulativeByDay(previous.timestamps) : null;
  });
  readonly overTimeChart = computed(() => signupsOverTimeOption(this.overTime(), this.previousOverTime(), this.store.previous()?.seasonName ?? null));
  readonly overTimeLabel = computed(() => {
    const previous = this.store.previous();
    const before = previous ? `; ${previous.seasonName} had ${previous.timestamps.length}` : '';
    return `Signups over ${plural(this.overTime().length, 'day')} since the first, ${this.signUps().length} in all${before}`;
  });

  private readonly account = inject(AccountService);
  private readonly dialog = inject(MatDialog);

  /** Staff add, correct and withdraw signups here (the page is public: nobody else is shown the controls); never of an imported season. */
  readonly canEdit = computed(() => {
    const summary = this.summary();
    return this.account.isEventOrganizer() && !!summary && !summary.isHistorical;
  });
  readonly withdrawError = this.store.withdrawError;
  readonly withdrawals = this.store.withdrawals;
  /** What staff were told of the last change: whether the player was sent a message, and why not. */
  readonly notice = this.store.notice;
  readonly displayedColumns = computed(() => [...BASE_COLUMNS, ...(this.canEdit() ? ['actions'] : [])]);
  /** The :seasonID of the route (0: the current season). Angular keeps this page when only it changes, so a new one
   * loads that season's signups in place of the ones shown. */
  readonly seasonID = input.required({ transform: (value: unknown) => numberAttribute(value, 0) });
  /** The season shown: the route's, or the current season's ID once known. */
  readonly shownSeasonID = this.store.shownSeasonID;

  constructor() {
    this.store.seasonID.use(this.seasonID);
    this.store.forStaff.use(this.canEdit);
  }

  /** Opens staff's signup form: for a player to add (none given), or to correct. */
  openForm(signup: SignupResponseDto | null): void {
    this.store.clearWithdrawError();
    this.dialog.open<StaffSignupDialogComponent, StaffSignupDialogData, StaffSignupResultDto | false>(StaffSignupDialogComponent, {
      width: '720px',
      maxWidth: '96vw',
      data: { seasonID: this.shownSeasonID(), player: signup ? { userID: signup.userID, name: signup.personName ?? '' } : null, signedUp: this.signUps().map(s => s.userID) },
    }).afterClosed().subscribe(saved => {
      if (saved)
        this.store.reload(saved.playerNotice);
    });
  }

  /** Asks staff which kind of withdrawal (the player can sign up again, or can't this season: the default), then withdraws the signup. */
  withdraw(signup: SignupResponseDto): void {
    this.store.clearWithdrawError();
    this.dialog.open<StaffWithdrawDialogComponent, StaffWithdrawDialogData, StaffWithdrawal>(StaffWithdrawDialogComponent, {
      width: '480px',
      maxWidth: '96vw',
      data: { playerName: signup.personName ?? '' },
    }).afterClosed().subscribe(choice => {
      if (choice !== undefined)
        this.store.withdraw(signup.userID, choice.canSignUpAgain, choice.reason);
    });
  }

  /** Lets a player who can't sign up again sign up again, without adding a signup. */
  allow(userID: number): void {
    this.store.allow(userID);
  }
}
