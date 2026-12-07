import { ChangeDetectionStrategy, Component, computed, inject, input, linkedSignal } from '@angular/core';
import { ChartComponent } from '@shared/charts/chart.component';
import { plural } from '@shared/pageMeta';
import { activityOption, activityYears } from '../profileCharts';
import { ActivityCalendarStore } from './activityCalendar.store';

/**
 * The nights a player played Halo Infinite matches on, a year at a time, as a calendar: busy weeks and gaps at a glance.
 * Nothing for a player with none.
 */
@Component({
  selector: 'app-activity-calendar',
  imports: [ChartComponent],
  template: `
    @if (years().length > 0) {
      <section class="hud-section hud-panel hud-panel--soft activity" aria-labelledby="activity-heading">
        <div class="activity__head">
          <h2 id="activity-heading" class="hud-h2">Games played</h2>
          @if (years().length > 1) {
            <div class="hud-tabs" role="group" aria-label="Year">
              @for (y of years(); track y) {
                <button type="button" class="hud-tab" [class.hud-tab--active]="year() === y" [attr.aria-pressed]="year() === y" (click)="year.set(y)">{{y}}</button>
              }
            </div>
          }
        </div>
        <app-chart [option]="chart()" [label]="label()" height="200px" />
      </section>
    }
  `,
  styles: `
    .activity__head { display: flex; flex-wrap: wrap; align-items: center; justify-content: space-between; gap: 12px; }
  `,
  changeDetection: ChangeDetectionStrategy.OnPush,
  providers: [ActivityCalendarStore],
})
export class ActivityCalendarComponent {
  private readonly store = inject(ActivityCalendarStore);

  readonly userID = input.required<number>();

  private readonly days = computed(() => this.store.days() ?? []);
  readonly years = computed(() => activityYears(this.days()));
  /** The year shown: the latest, until another is picked. */
  readonly year = linkedSignal({ source: this.years, computation: years => years[0] });
  readonly chart = computed(() => activityOption(this.days(), this.year()));
  readonly label = computed(() => {
    const inYear = this.days().filter(d => d.date.startsWith(`${this.year()}-`));
    const games = inYear.reduce((total, d) => total + d.games, 0);
    return `Games played in ${this.year()}: ${plural(games, 'game')} over ${plural(inYear.length, 'night')}`;
  });

  constructor() {
    this.store.userID.use(this.userID);
  }
}
