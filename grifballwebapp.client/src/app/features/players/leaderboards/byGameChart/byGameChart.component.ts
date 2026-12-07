import { ChangeDetectionStrategy, Component, computed, inject, input, signal } from '@angular/core';
import type { LeaderboardFilter } from '@api/models';
import { ChartComponent } from '@shared/charts/chart.component';
import { ByGameChartStore } from './byGameChart.store';
import { ByGameMetric, leadersByGame, leadersByGameOption } from './leadersByGame';

const METRICS: { id: ByGameMetric; label: string }[] = [
  { id: 'goals', label: 'Goals' },
  { id: 'kills', label: 'Kills' },
  { id: 'carrierKills', label: 'Carrier stops' },
  { id: 'gamesPlayed', label: 'Games' },
];

/** The all-time leaders on a stat, each one's total split by the Halo game it was earned in. */
@Component({
  selector: 'app-by-game-chart',
  imports: [ChartComponent],
  template: `
    @if (data().bars.length > 0) {
      <section class="hud-section hud-panel hud-panel--soft by-game" aria-labelledby="by-game-title">
        <div class="by-game__head">
          <h2 id="by-game-title" class="hud-h2">Leaders by game</h2>
          <div class="hud-tabs" role="group" aria-label="Stat">
            @for (m of metrics; track m.id) {
              <button type="button" class="hud-tab" [class.hud-tab--active]="metric() === m.id" [attr.aria-pressed]="metric() === m.id" (click)="metric.set(m.id)">{{m.label}}</button>
            }
          </div>
        </div>
        <app-chart [option]="chart()" [label]="label()" height="420px" />
      </section>
    }
  `,
  styles: `
    .by-game { padding: 16px 18px 8px; margin-bottom: 24px; }
    .by-game__head { display: flex; flex-wrap: wrap; align-items: center; justify-content: space-between; gap: 12px; }
  `,
  changeDetection: ChangeDetectionStrategy.OnPush,
  providers: [ByGameChartStore],
})
export class ByGameChartComponent {
  private readonly store = inject(ByGameChartStore);

  /** The formats the boards count. */
  readonly formats = input.required<LeaderboardFilter[]>();

  readonly metrics = METRICS;
  readonly metric = signal<ByGameMetric>('goals');
  readonly data = computed(() => leadersByGame(this.store.data()?.leaders ?? [], this.metric()));
  readonly chart = computed(() => leadersByGameOption(this.data()));
  readonly label = computed(() => {
    const metric = METRICS.find(m => m.id === this.metric())!.label.toLowerCase();
    return `All-time ${metric} leaders by game: ` + this.data().bars
      .map(b => `${b.gamertag} ${b.total} (` + [...b.games.entries()].map(([game, value]) => `${game} ${value}`).join(', ') + ')').join('; ');
  });

  constructor() {
    this.store.formats.use(this.formats);
  }
}
