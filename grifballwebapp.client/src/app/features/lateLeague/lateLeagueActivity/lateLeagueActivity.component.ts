import { ChangeDetectionStrategy, Component, computed, inject } from '@angular/core';
import { ChartComponent } from '@shared/charts/chart.component';
import { plural } from '@shared/pageMeta';
import { queueActivityOption } from '../lateLeagueCharts';
import { ACTIVITY_DAYS, LateLeagueActivityStore } from './lateLeagueActivity.store';

/** Late League night by night over the last weeks: matches played and players in them. Nothing for fewer than two nights. */
@Component({
  selector: 'app-late-league-activity',
  imports: [ChartComponent],
  template: `
    @if (view(); as v) {
      <div class="activity">
        <h3 class="activity__title">The last {{days}} days</h3>
        <app-chart [option]="v.option" [label]="v.label" height="280px" />
      </div>
    }
  `,
  styles: `
    .activity { margin: 8px 0 20px; }
    .activity__title { margin: 0 0 4px; font-size: var(--hud-text-body); color: var(--hud-heading); }
  `,
  changeDetection: ChangeDetectionStrategy.OnPush,
  providers: [LateLeagueActivityStore],
})
export class LateLeagueActivityComponent {
  private readonly store = inject(LateLeagueActivityStore);

  readonly days = ACTIVITY_DAYS;
  /** The chart and its words; null under two nights. */
  readonly view = computed(() => {
    const nights = this.store.nights();
    if (nights.length < 2) return null;
    const matches = nights.reduce((total, n) => total + n.matches, 0);
    const busiest = nights.reduce((best, n) => (n.matches > best.matches ? n : best), nights[0]);
    const label = `Late League over the last ${ACTIVITY_DAYS} days: ${plural(matches, 'match', 'matches')} on ${plural(nights.length, 'night')}, the busiest ${busiest.date} with ${busiest.matches}`;
    return { option: queueActivityOption(nights), label };
  });
}
