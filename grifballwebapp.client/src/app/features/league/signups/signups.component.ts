import { DatePipe } from '@angular/common';
import { ChangeDetectionStrategy, Component, computed, inject, input, numberAttribute } from '@angular/core';
import { RouterLink } from '@angular/router';
import { MatTableModule } from '@angular/material/table';
import { SeasonTabsComponent } from '../season/seasonTabs/seasonTabs.component';
import { DataNoticeComponent } from '@shared/dataNotice/dataNotice.component';
import { SkeletonComponent } from '@shared/skeleton/skeleton.component';
import { ChartComponent } from '@shared/charts/chart.component';
import { availability, availabilityOption, cumulativeByDay, describeAvailability, signupsOverTimeOption } from './signupsCharts';
import { missing } from '../season/seasonSummary';
import { SignupsStore } from './signups.store';

@Component({
    selector: 'app-signups',
    imports: [
        MatTableModule,
        SeasonTabsComponent,
        DataNoticeComponent,
        SkeletonComponent,
        RouterLink,
        DatePipe,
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
  readonly overTimeChart = computed(() => signupsOverTimeOption(this.overTime(), null, null));
  readonly overTimeLabel = computed(() => `Signups over ${this.overTime().length} days since the first, ${this.signUps().length} in all`);

  public displayedColumns: string[] = ['personName', 'timestamp', 'teamName', 'willCaptain', 'requiresAssistanceDrafting'];
  /** The :seasonID of the route (0: the current season). Angular keeps this page when only it changes, so a new one
   * loads that season's signups in place of the ones shown. */
  readonly seasonID = input.required({ transform: (value: unknown) => numberAttribute(value, 0) });
  /** The season shown: the route's, or the current season's ID once known. */
  readonly shownSeasonID = this.store.shownSeasonID;

  constructor() {
    this.store.seasonID.use(this.seasonID);
  }
}
