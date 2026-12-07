import { ChangeDetectionStrategy, Component, computed, inject, input, linkedSignal } from '@angular/core';
import { MatFormFieldModule } from '@angular/material/form-field';
import { MatSelectModule } from '@angular/material/select';
import { Router } from '@angular/router';
import type { SeasonPlayerStatDto } from '@api/models';
import { ChartClick, ChartComponent } from '@shared/charts/chart.component';
import type { LeaderboardMetric, MetricDefinition } from '../seasonPlayerStats/seasonLeaderboard';
import { carryOption, carryPoints, CarryPoint, statLeaders, statLeadersOption, teamStrengthOption, teamStrengths } from './seasonCharts';

/**
 * The season's stats as charts, above the leaderboard cards: the leaders on a stat the visitor picks, who carries and
 * who stops (a bubble per player), and each team's strengths. A bar or bubble opens that player's profile.
 */
@Component({
  selector: 'app-season-charts',
  imports: [ChartComponent, MatFormFieldModule, MatSelectModule],
  templateUrl: './seasonCharts.component.html',
  styleUrl: './seasonCharts.component.scss',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class SeasonChartsComponent {
  private readonly router = inject(Router);

  /** The phase's stats, a row per player (their teams' lines added up). */
  readonly players = input.required<SeasonPlayerStatDto[]>();
  /** The phase's stat lines as they are, a line per player and team. */
  readonly lines = input.required<SeasonPlayerStatDto[]>();
  /** The stats the season has (its cards'), to pick the leaders chart's from. */
  readonly metrics = input.required<MetricDefinition[]>();

  /** The leaders chart's stat: goals when the season has them, else its first. */
  readonly metric = linkedSignal<MetricDefinition[], LeaderboardMetric | null>({
    source: this.metrics,
    computation: (metrics, previous) => {
      if (previous?.value && metrics.some(m => m.id === previous.value)) return previous.value;
      return (metrics.find(m => m.id === 'goals') ?? metrics[0])?.id ?? null;
    },
  });
  readonly metricLabel = computed(() => this.metrics().find(m => m.id === this.metric())?.label ?? '');

  readonly leaders = computed(() => {
    const metric = this.metric();
    return metric ? statLeaders(this.players(), metric) : [];
  });
  readonly leadersChart = computed(() => statLeadersOption(this.leaders(), this.metricLabel()));
  readonly leadersLabel = computed(() => `${this.metricLabel()} leaders: `
    + this.leaders().map(b => `${b.gamertag} ${b.valueText}`).join(', '));

  /** The player's team, as the scatter colors them: their first team of the phase. */
  private readonly teamOf = computed(() => {
    const teams = new Map<number, string | null>();
    for (const line of this.lines())
      if (!teams.has(line.userID) || teams.get(line.userID) == null) teams.set(line.userID, line.teamName);
    return teams;
  });
  readonly carry = computed(() => carryPoints(this.players(), id => this.teamOf().get(id) ?? null));
  readonly carryChart = computed(() => carryOption(this.carry()));
  readonly carryLabel = computed(() => `${this.carry().x} against ${this.carry().y.toLowerCase()} for ${this.carry().points.length} players, a bubble each sized by games played`);

  readonly teams = computed(() => teamStrengths(this.lines()));
  readonly teamsChart = computed(() => teamStrengthOption(this.teams()));
  readonly teamsLabel = computed(() => 'Goals, kills and carrier stops per player-game by team: '
    + this.teams().map(t => `${t.teamName} ${t.goals} goals, ${t.kills} kills, ${t.stops} stops`).join('; '));

  /** Opens the profile of the leader whose bar was clicked. */
  openLeader(click: ChartClick): void {
    // The bars are drawn bottom up: the leader is the last
    const bars = this.leaders();
    const bar = bars[bars.length - 1 - click.dataIndex];
    if (bar) void this.router.navigate(['/profile', bar.userID]);
  }

  /** Opens the profile of the player whose bubble was clicked. */
  openPlayer(click: ChartClick): void {
    const name = click.seriesName;
    const points = this.carry().points.filter(p => (p.teamName ?? 'No team') === name);
    const point: CarryPoint | undefined = points[click.dataIndex];
    if (point) void this.router.navigate(['/profile', point.userID]);
  }
}
