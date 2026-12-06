import { ChangeDetectionStrategy, Component, computed, inject, input } from '@angular/core';
import { ChartComponent } from '@shared/charts/chart.component';
import { plural } from '@shared/pageMeta';
import { mmrHistoryOption } from '../profileCharts';
import { MmrHistoryStore } from './mmrHistory.store';

/** A player's Late League MMR over time, game by game, staff adjustments pinned. Nothing for a player with no change kept. */
@Component({
  selector: 'app-mmr-history',
  imports: [ChartComponent],
  template: `
    @if (chart(); as option) {
      <div class="mmr-history">
        <h3 class="mmr-history__title">MMR over time</h3>
        <app-chart [option]="option" [label]="label()" height="300px" />
      </div>
    }
  `,
  styles: `
    .mmr-history { margin-top: 20px; }
    .mmr-history__title { margin: 0 0 4px; font-size: var(--hud-text-body); color: var(--hud-heading); }
  `,
  changeDetection: ChangeDetectionStrategy.OnPush,
  providers: [MmrHistoryStore],
})
export class MmrHistoryComponent {
  private readonly store = inject(MmrHistoryStore);

  readonly userID = input.required<number>();

  readonly chart = computed(() => {
    const history = this.store.data();
    return history?.points.length ? mmrHistoryOption(history.start, history.points) : null;
  });
  readonly label = computed(() => {
    const history = this.store.data();
    if (!history) return '';
    const games = history.points.filter(p => p.kind === 'Game').length;
    const adjustments = history.points.length - games;
    return `Late League MMR from ${history.start} to ${history.current} over ${plural(games, 'game')} and ${plural(adjustments, 'staff adjustment')}`;
  });

  constructor() {
    this.store.userID.use(this.userID);
  }
}
