import { ChangeDetectionStrategy, Component, computed, inject, input } from '@angular/core';
import type { GameCareerSummaryDto } from '@api/models';
import { ChartComponent } from '@shared/charts/chart.component';
import { playStyle, playStyleOption } from '../profileCharts';
import { PlayStyleStore } from './playStyle.store';

/**
 * How a player plays against the league as a whole, as a radar: their rates a game set against the league's, in the
 * game chosen (or all of them). Nothing until the league's totals are in, or when the player has under three rates.
 */
@Component({
  selector: 'app-play-style',
  imports: [ChartComponent],
  template: `
    @if (chart(); as option) {
      <div class="play-style">
        <h3 class="play-style__title">Play style vs the league</h3>
        <app-chart [option]="option" [label]="label()" height="340px" />
      </div>
    }
  `,
  styles: `
    .play-style { margin-top: 20px; }
    .play-style__title { margin: 0 0 4px; font-size: var(--hud-text-body); color: var(--hud-heading); }
  `,
  changeDetection: ChangeDetectionStrategy.OnPush,
  providers: [PlayStyleStore],
})
export class PlayStyleComponent {
  private readonly store = inject(PlayStyleStore);

  /** The player's career in the game chosen (or across games). */
  readonly career = input.required<GameCareerSummaryDto | null>();
  /** The game chosen, by its slug; 'all' for every game. */
  readonly game = input('all');
  /** The player's name, for the chart's legend. */
  readonly name = input('Player');

  /** The league's totals in the game chosen. */
  private readonly league = computed(() => {
    const charts = this.store.league();
    if (!charts) return null;
    return this.game() === 'all' ? charts.league : charts.leagueByGame.find(g => g.gameVersionSlug === this.game()) ?? null;
  });
  readonly spokes = computed(() => {
    const career = this.career();
    const league = this.league();
    return career && league ? playStyle(career, league) : [];
  });
  readonly chart = computed(() => this.spokes().length >= 3 ? playStyleOption(this.spokes(), this.name()) : null);
  readonly label = computed(() => `${this.name()}'s play style against the league's average: `
    + this.spokes().map(s => `${s.name} ${s.player} (league ${s.league})`).join(', '));
}
