import { ChangeDetectionStrategy, Component, computed, input } from '@angular/core';
import { ChartComponent } from '@shared/charts/chart.component';
import { describeSides, flowGames, headToHeadOption, seriesFlowOption, seriesSideStats } from '../../matchCharts';

type Game = { matchNumber: number; homeScore?: number | null; awayScore?: number | null };
type Line = { kills: number; deaths: number; assists: number; bombScores: number };

/**
 * A series as charts, under its box scores: the series game by game (from two scored games), and the two sides' totals
 * on the scoreboard shown (a game, or the series), head to head.
 */
@Component({
  selector: 'app-series-charts',
  imports: [ChartComponent],
  template: `
    @if (flowChart() || headToHeadChart()) {
      <div class="series-charts">
        @if (flowChart(); as chart) {
          <div class="series-chart hud-panel hud-panel--soft">
            <h3>Series flow</h3>
            <app-chart [option]="chart" [label]="flowLabel()" height="280px" />
          </div>
        }
        @if (headToHeadChart(); as chart) {
          <div class="series-chart hud-panel hud-panel--soft">
            <h3>Head to head · {{ title() }}</h3>
            <app-chart [option]="chart" [label]="headToHeadLabel()" height="280px" />
          </div>
        }
      </div>
    }
  `,
  styles: `
    .series-charts { display: grid; grid-template-columns: repeat(auto-fit, minmax(min(100%, 420px), 1fr)); gap: 16px; margin-top: 16px; }
    .series-chart { padding: 12px 16px 6px; min-width: 0; }
    h3 { margin: 0; font-size: var(--hud-text-table); font-weight: 700; color: var(--hud-heading); }
  `,
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class SeriesChartsComponent {
  /** The series' reported games. */
  readonly games = input.required<readonly Game[]>();
  /** The scoreboard shown: its title ("Game 2", "Series Totals") and each side's players. */
  readonly title = input.required<string>();
  readonly homePlayers = input.required<readonly Line[]>();
  readonly awayPlayers = input.required<readonly Line[]>();
  readonly homeName = input.required<string>();
  readonly awayName = input.required<string>();

  readonly flow = computed(() => flowGames(this.games()));
  readonly flowChart = computed(() => this.flow().length >= 2 ? seriesFlowOption(this.flow(), this.homeName(), this.awayName()) : null);
  readonly flowLabel = computed(() => describeSides('Series flow', this.flow(), this.homeName(), this.awayName()));

  readonly sideStats = computed(() => this.homePlayers().length || this.awayPlayers().length ? seriesSideStats(this.homePlayers(), this.awayPlayers()) : []);
  readonly headToHeadChart = computed(() => this.sideStats().length ? headToHeadOption(this.sideStats(), this.homeName(), this.awayName()) : null);
  readonly headToHeadLabel = computed(() => describeSides(`Head to head, ${this.title()}`, this.sideStats(), this.homeName(), this.awayName()));
}
