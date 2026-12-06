import { ChangeDetectionStrategy, Component, computed, inject, input } from '@angular/core';
import { ChartComponent } from '@shared/charts/chart.component';
import { describeRace, standingsRaceOption } from './standingsRace';
import { StandingsRaceStore } from './standingsRace.store';

/**
 * The regular season's standings week by week, as a bump chart: who climbed and who fell. Its matches only (the bracket
 * comes after it) and ties by name, so where it ends can differ from the standings, which count the bracket too. Shown
 * from two weeks of results; nothing for a season without them (its records from its spreadsheet).
 */
@Component({
  selector: 'app-standings-race',
  imports: [ChartComponent],
  template: `
    @if (view(); as v) {
      <section class="hud-section hud-panel hud-panel--soft standings-race" aria-labelledby="standings-race">
        <h2 id="standings-race" class="hud-h2">Standings race</h2>
        <p class="hud-muted standings-race__note">The regular season, week by week.</p>
        <app-chart [option]="v.option" [label]="v.label" [height]="v.height" />
      </section>
    }
  `,
  styles: `
    .standings-race { padding: 16px 18px 8px; }
    .standings-race__note { margin: 0; }
  `,
  changeDetection: ChangeDetectionStrategy.OnPush,
  providers: [StandingsRaceStore],
})
export class StandingsRaceComponent {
  private readonly store = inject(StandingsRaceStore);

  readonly seasonID = input.required<number>();

  /** The chart, its words and its height (tall enough to tell each team's line apart); null under two weeks. */
  readonly view = computed(() => {
    const race = this.store.data();
    if (!race || race.weeks.length < 2) return null;
    return {
      option: standingsRaceOption(race.weeks, race.teams),
      label: describeRace(race.weeks, race.teams),
      height: `${Math.max(280, 40 * race.teams.length + 60)}px`,
    };
  });

  constructor() {
    this.store.seasonID.use(this.seasonID);
  }
}
