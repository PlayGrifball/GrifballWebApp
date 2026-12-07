import { ChangeDetectionStrategy, Component, computed, input, signal } from '@angular/core';
import type { SeasonPlayerStatDto } from '@api/models';
import { ChartComponent } from '@shared/charts/chart.component';
import { rosterShareOption, rosterShares, ShareStat } from '../../../teamCharts';

const STATS: { id: ShareStat; label: string; unit: string }[] = [
  { id: 'goals', label: 'Goals', unit: 'goals' },
  { id: 'kills', label: 'Kills', unit: 'kills' },
  { id: 'carrierKills', label: 'Carrier stops', unit: 'stops' },
];

/** Who on the team did what share of its goals (or kills, or carrier stops), as a donut, from its players' stats. */
@Component({
  selector: 'app-team-share',
  imports: [ChartComponent],
  template: `
    @if (shares().length > 1) {
      <section class="team-share hud-panel hud-panel--soft" aria-labelledby="team-share-title">
        <header class="team-share__head">
          <h3 id="team-share-title" class="team-share__title">Roster contribution</h3>
          <div class="hud-tabs" role="group" aria-label="Stat shared out">
            @for (s of stats; track s.id) {
              <button type="button" class="hud-tab" [class.hud-tab--active]="stat() === s.id" [attr.aria-pressed]="stat() === s.id" (click)="stat.set(s.id)">{{s.label}}</button>
            }
          </div>
        </header>
        <app-chart [option]="chart()" [label]="label()" height="300px" />
      </section>
    }
  `,
  styles: `
    .team-share { padding: 14px 18px 8px; margin: 16px 0; }
    .team-share__head { display: flex; flex-wrap: wrap; align-items: center; justify-content: space-between; gap: 12px; }
    .team-share__title { margin: 0; font-size: var(--hud-text-body); font-weight: 700; color: var(--hud-heading); }
  `,
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class TeamShareComponent {
  /** The team's players' stat lines (any phases: a player's are added up). */
  readonly players = input.required<SeasonPlayerStatDto[]>();

  readonly stats = STATS;
  readonly stat = signal<ShareStat>('goals');
  private readonly unit = computed(() => STATS.find(s => s.id === this.stat())!.unit);

  readonly shares = computed(() => rosterShares(this.players(), this.stat()));
  readonly chart = computed(() => rosterShareOption(this.shares(), this.unit()));
  readonly label = computed(() => `Share of the team's ${this.unit()}: ` + this.shares().map(s => `${s.name} ${s.value}`).join(', '));
}
