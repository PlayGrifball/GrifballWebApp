import { ChangeDetectionStrategy, Component, computed, inject, input } from '@angular/core';
import { ChartComponent } from '@shared/charts/chart.component';
import { plural } from '@shared/pageMeta';
import { mmrHistoryOption } from '../profileCharts';
import { MmrHistoryStore } from './mmrHistory.store';

/** A player's Late League MMR over time, game by game, each change no game made (staff's, a low-priority forfeit, a merge) pinned. Nothing for a player with no change kept. */
@Component({
  selector: 'app-mmr-history',
  imports: [ChartComponent],
  template: `
    @if (view(); as v) {
      <div class="mmr-history">
        <h3 class="mmr-history__title">MMR over time</h3>
        <app-chart [option]="v.option" [label]="v.label" height="300px" />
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

  /** The chart and its words; null for a player with no change kept. */
  readonly view = computed(() => {
    const history = this.store.data();
    if (!history?.points.length) return null;
    const games = history.points.filter(p => p.kind === 'Game').length;
    const others = history.points.length - games;
    return {
      option: mmrHistoryOption(history.start, history.points),
      label: `Late League MMR from ${history.start} to ${history.current} over ${plural(games, 'game')} and ${plural(others, 'other change')} (staff, low priority, merges)`,
    };
  });

  constructor() {
    this.store.userID.use(this.userID);
  }
}
