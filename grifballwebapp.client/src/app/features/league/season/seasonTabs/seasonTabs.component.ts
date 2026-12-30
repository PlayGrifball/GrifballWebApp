import { ChangeDetectionStrategy, Component, computed, input } from '@angular/core';
import { RouterLink } from '@angular/router';

export type SeasonTab = 'overview' | 'schedule' | 'bracket' | 'teams' | 'leaderboards' | 'grades' | 'signups' | 'rules';

interface TabLink {
  id: SeasonTab;
  title: string;
  link: (string | number)[];
  queryParams?: Record<string, string>;
}

/** The section links shared by the season page and its sub-pages. */
@Component({
  selector: 'app-season-tabs',
  imports: [RouterLink],
  template: `
    <nav class="hud-tabs" aria-label="Season sections">
      @for (tab of tabs(); track tab.id) {
        <a class="hud-tab" [class.hud-tab--active]="tab.id === active()"
           [attr.aria-current]="tab.id === active() ? 'page' : null"
           [routerLink]="tab.link" [queryParams]="tab.queryParams">{{tab.title}}</a>
      }
    </nav>
  `,
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class SeasonTabsComponent {
  /** The page's season. Given by the page (not read from its route once), so the links follow it to another season. */
  readonly seasonID = input.required<number>();
  readonly active = input.required<SeasonTab>();
  /** Whether the season has player stats; false hides the Leaderboards tab unless it is already the active page. */
  readonly showLeaderboards = input(true);
  /** Whether the season has published rules; false hides the Rules tab unless it is already the active page. */
  readonly showRules = input(false);

  readonly tabs = computed<TabLink[]>(() => {
    const season = ['/season', this.seasonID()];
    const includeRules = this.active() === 'rules' || this.showRules();
    const includeLeaderboards = this.active() === 'leaderboards' || this.showLeaderboards();
    return [
      { id: 'overview', title: 'Overview', link: season },
      { id: 'schedule', title: 'Schedule', link: season, queryParams: { tab: 'schedule' } },
      { id: 'bracket', title: 'Bracket', link: season, queryParams: { tab: 'bracket' } },
      { id: 'teams', title: 'Teams', link: [...season, 'teams'] },
      ...(includeLeaderboards ? [{ id: 'leaderboards' as const, title: 'Leaderboards', link: [...season, 'leaderboards'] }] : []),
      { id: 'grades', title: 'Player grades', link: [...season, 'playergrades'] },
      { id: 'signups', title: 'Signups', link: [...season, 'signups'] },
      ...(includeRules ? [{ id: 'rules' as const, title: 'Rules', link: [...season, 'rules'] }] : []),
    ];
  });
}
