import { DatePipe } from '@angular/common';
import { ProfilePictureComponent } from '@shared/profilePicture/profilePicture.component';
import { TeamShareComponent } from './teamShare/teamShare.component';
import { ChangeDetectionStrategy, Component, computed, input, inject } from '@angular/core';
import { rxResource } from '@angular/core/rxjs-interop';
import { catchError, of } from 'rxjs';
import { SeasonSummaryService } from '../seasonSummary';
import { MatButtonModule } from '@angular/material/button';
import { MatIcon } from '@angular/material/icon';
import { MatTableModule } from '@angular/material/table';
import { RouterModule } from '@angular/router';
import { ToDatePipe } from '@shared/toDate.pipe';
import { SeasonTabsComponent } from '../seasonTabs/seasonTabs.component';
import { BackfilledBannerComponent, DataNoticeComponent } from '@shared/dataNotice/dataNotice.component';
import { SeasonPlayerStatsComponent } from '../seasonPlayerStats/seasonPlayerStats.component';
import { VodListComponent } from '@shared/vodList/vodList.component';
import { CalendarSubscribeComponent } from '@shared/calendarSubscribe/calendarSubscribe.component';
import type { TeamDto } from '@api/models';
import { describePage, PageDescription } from '@shared/pageMeta';
import { SkeletonComponent } from '@shared/skeleton/skeleton.component';
import { TeamStore } from './team.store';
import { AccountService } from '@core/auth/account.service';
import { TeamTradesComponent } from './teamTrades/teamTrades.component';
import { TeamAvailabilityComponent } from './teamAvailability/teamAvailability.component';
import { MatchCalendarComponent } from '../matchCalendar/matchCalendar.component';
import { missingTeam } from '@shared/missingTeam';
import { teamCalendarMatches } from './teamCalendar';
import { SourceButtonComponent } from '@shared/sourceButton/sourceButton.component';
import { TeamSpartansComponent } from '../../../players';
import { RosterStaffComponent } from './rosterStaff/rosterStaff.component';
import { leftText } from './leftText';

/** The team as search results and link previews show it: its name and season, record, titles and roster. */
export function describeTeam(team: TeamDto): PageDescription {
  // The tiers it won, named as titles ("Gold champions", not a bare "Gold")
  const record = [`${team.wins}–${team.losses}`, ...team.titles.map(tier => `${tier} champions`)].join(', ');
  const season = `${team.season.leagueName} ${team.season.seasonName}`;
  const parts = [`${team.teamName} in ${season}: ${record}.`];
  if (team.players.length)
    parts.push(`Roster: ${team.players.map(p => p.gamertag).join(', ')}.`);
  parts.push('Matches and player stats.');
  return {
    title: `${team.teamName} · ${team.season.seasonName}`,
    description: parts.join(' '),
  };
}

@Component({
    selector: 'app-team',
    imports: [TeamShareComponent, 
        ProfilePictureComponent,
        MatButtonModule,
        SeasonTabsComponent,
        MatTableModule,
        RouterModule,
        MatIcon,
        ToDatePipe,
        BackfilledBannerComponent,
        DataNoticeComponent,
        SeasonPlayerStatsComponent,
        VodListComponent,
        DatePipe,
        TeamAvailabilityComponent,
        TeamTradesComponent,
        CalendarSubscribeComponent,
        SkeletonComponent,
        SourceButtonComponent,
        TeamSpartansComponent,
        MatchCalendarComponent,
        RosterStaffComponent,
    ],
    templateUrl: './team.component.html',
    styleUrl: './team.component.scss',
    changeDetection: ChangeDetectionStrategy.OnPush,
    providers: [TeamStore],
})
export class TeamComponent {
  private readonly store = inject(TeamStore);
  private readonly account = inject(AccountService);
  private readonly summaries = inject(SeasonSummaryService);

  teamID = input.required<number>();
  seasonID = input.required<number>();
  /** The team's matches as a calendar feed, on the API. */
  readonly calendarPath = computed(() => `teams/${this.teamID()}/calendar.ics`);

  readonly team = this.store.team;
  /** Why a player left, for the list of former players. */
  readonly leftText = leftText;
  /** The season's summary, only for whether it has player stats (the Leaderboards tab); none while it loads or if it fails. */
  private readonly summary = rxResource({
    params: () => this.seasonID(),
    stream: ({ params }) => this.summaries.get(params).pipe(catchError(() => of(null))),
  });
  /** The Leaderboards tab: hidden for a season without player stats, as on the season pages. */
  readonly showLeaderboards = computed(() => {
    const summary = this.summary.hasValue() ? this.summary.value() : null;
    return summary == null || summary.playerStatCount > 0;
  });
  /** The Rules tab: only for a season with published rules, as on the season pages. */
  readonly showRules = computed(() => this.summary.hasValue() && this.summary.value()?.hasRules === true);
  readonly teamFirstLoad = this.store.teamFirstLoad;
  readonly matches = this.store.matches;
  /** The matches have loaded: a backfilled or ended season without any says so. */
  readonly matchesLoaded = this.store.matchesLoaded;
  readonly matchesFirstLoad = this.store.matchesFirstLoad;
  readonly matchesFailed = this.store.matchesFailed;
  readonly matchCount = computed(() => this.matches().length);
  /** The team's season was imported from the historical archive; so taken too when the team can't be read, which promises
   * nothing still to come. */
  readonly archived = computed(() => this.team()?.season.isHistorical ?? true);
  /** What the matches call an opponent there is no team for: nothing until the team, which says, is in. */
  readonly missingOpponent = computed(() => this.teamFirstLoad() ? '' : missingTeam(this.archived()));
  /** The matches with a time, on the team's calendar: not shown without any, nor until the team is in. */
  readonly calendarMatches = computed(() => this.teamFirstLoad() ? [] : teamCalendarMatches(this.matches(), this.archived()));
  /** No matches, and none to come: the team's season was backfilled or is over. */
  readonly noMatches = computed(() => {
    const team = this.team();
    return !!team && (team.season.isHistorical || team.season.hasEnded) && this.matchesLoaded() && this.matchCount() === 0;
  });

  /**
   * The players whose Spartans stand in a row at the top, in 3D: only for a Halo Infinite season, the one game the
   * Spartans are rendered from. A draft captain counts as a captain.
   */
  readonly lineupPlayers = computed(() => {
    const team = this.team();
    if (team?.season.gameVersionSlug !== 'infinite') return [];
    return team.players
      .filter(p => !!p.userID)
      .map(p => ({ userID: p.userID, gamertag: p.gamertag || 'Unknown Spartan', isCaptain: p.isCaptain || p.draftCaptainOrder != null }));
  });

  /** The team's availability is shown to those signed in (its API is theirs alone); it says who may change it. */
  readonly signedIn = this.account.isLoggedIn;
  /** The viewer captains the team: its trades, theirs to answer, are the first thing on the page. */
  readonly isCaptain = computed(() => {
    const me = this.account.personID();
    return me !== null && (this.team()?.players.some(p => p.userID === me && p.isCaptain) ?? false);
  });
  /** Staff change the roster here while it is open to them (the server says: once its draft is over or the season has started). */
  readonly canChangeRoster = computed(() => this.account.isEventOrganizer() && (this.team()?.rosterOpen ?? false));
  displayedColumns: string[] = ['otherTeam', 'score', 'result', 'scheduledTime', 'matchPage'];

  /** The roster was changed here: the team again. */
  reload(): void {
    this.store.reload();
  }

  constructor() {
    this.store.teamID.use(this.teamID);
    this.store.seasonID.use(this.seasonID);
    describePage(() => {
      const team = this.team();
      return team ? describeTeam(team) : null;
    });
  }
}
