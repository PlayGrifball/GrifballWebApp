import { ChangeDetectionStrategy, Component, computed, inject, input } from '@angular/core';
import { ChartComponent } from '@shared/charts/chart.component';
import { describeRace, standingsRaceOption } from './standingsRace';
import { StandingsRaceStore } from './standingsRace.store';

/**
 * The season's standings week by week, as a bump chart: who climbed and who fell, ending in the table above. Shown from
 * two weeks of results; nothing for a season without them (its records from its spreadsheet).
 */
@Component({
  selector: 'app-standings-race',
  imports: [ChartComponent],
  template: `
    @if (chart(); as option) {
      <section class="hud-section hud-panel hud-panel--soft standings-race" aria-labelledby="standings-race">
        <h2 id="standings-race" class="hud-h2">Standings race</h2>
        <app-chart [option]="option" [label]="label()" [height]="height()" />
      </section>
    }
  `,
  styles: `.standings-race { padding: 16px 18px 8px; }`,
  changeDetection: ChangeDetectionStrategy.OnPush,
  providers: [StandingsRaceStore],
})
export class StandingsRaceComponent {
  private readonly store = inject(StandingsRaceStore);

  readonly seasonID = input.required<number>();

  readonly chart = computed(() => {
    const race = this.store.data();
    return race && race.weeks.length >= 2 ? standingsRaceOption(race.weeks, race.teams) : null;
  });
  readonly label = computed(() => {
    const race = this.store.data();
    return race ? describeRace(race.weeks, race.teams) : '';
  });
  /** Tall enough for each team's line to be told apart. */
  readonly height = computed(() => `${Math.max(280, 40 * (this.store.data()?.teams.length ?? 0) + 60)}px`);

  constructor() {
    this.store.seasonID.use(this.seasonID);
  }
}
