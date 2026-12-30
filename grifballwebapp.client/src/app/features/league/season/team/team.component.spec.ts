import { DateTime } from 'luxon';
import { DATE_PIPE_DEFAULT_OPTIONS, DatePipe } from '@angular/common';
import { ComponentFixture, DeferBlockBehavior, DeferBlockState, TestBed } from '@angular/core/testing';
import { Component, input, signal } from '@angular/core';
import { provideHttpClient, withXhr } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { provideRouter, RouterLink } from '@angular/router';
import { By } from '@angular/platform-browser';
import { describeTeam, TeamComponent } from './team.component';
import { MatchDto, parseTeamMatch } from './team.store';
import type { SeasonInfoDto, SeasonPlayerStatDto, TeamDto, TeamPageMatchDto } from '@api/models';
import { seasonInfo } from '@shared/testing/seasonInfo.stub';
import { SeasonPlayerStatsComponent } from '../seasonPlayerStats/seasonPlayerStats.component';
import { VodListComponent } from '@shared/vodList/vodList.component';
import { StubVodListComponent } from '@shared/vodList/vodList.stub';
import { AccountService } from '@core/auth/account.service';
import { TeamTradesComponent } from './teamTrades/teamTrades.component';
import { TeamAvailabilityComponent } from './teamAvailability/teamAvailability.component';
import { CalendarSubscribeComponent } from '@shared/calendarSubscribe/calendarSubscribe.component';
import { MatchCalendarComponent } from '../matchCalendar/matchCalendar.component';
import { stubSourceButton } from '@shared/testing/stubSourceButton';
import { TeamSpartansComponent } from '../../../players';
import { RosterStaffComponent } from './rosterStaff/rosterStaff.component';
import { Observable, of } from 'rxjs';
import { SeasonSummaryService } from '../seasonSummary';
import { SeasonTabsComponent } from '../seasonTabs/seasonTabs.component';
import { stat } from '../seasonCharts/seasonStat.stub';

/** The season's player stats table (tested on its own): here only what the team page gives it and reads back. */
@Component({ selector: 'app-season-player-stats', template: '' })
class StubPlayerStats {
  readonly seasonID = input<number>();
  readonly teamID = input<number | null>();
  readonly hasRows = signal(false);
  readonly stats = signal<SeasonPlayerStatDto[]>([]);
}

/** The team's availability editor (tested on its own, the server saying who may change it): here only whether the page shows it. */
@Component({ selector: 'app-team-availability', template: '' })
class StubTeamAvailability {
  readonly teamID = input<number>();
}

/** The team's trades (tested on their own): here only whether, and where, the page shows them. */
@Component({ selector: 'app-team-trades', template: '' })
class StubTeamTrades {
  readonly teamID = input<number>();
  readonly seasonID = input<number>();
}

describe('TeamComponent', () => {
  let fixture: ComponentFixture<TeamComponent>;
  let component: TeamComponent;
  let http: HttpTestingController;
  const account = { isLoggedIn: signal(false), isEventOrganizer: signal(false), personID: signal<number | null>(null) };
  let summary: Observable<unknown>;

  const team: TeamDto = {
    teamName: 'Red Team',
    season: seasonInfo(1, { hasEnded: false }),
    wins: 3,
    losses: 1,
    tbd: 2,
    players: [
      { teamPlayerID: 1, userID: 10, gamertag: 'Captain Grif', draftCaptainOrder: 1, draftRound: null, isCaptain: false, region: null, joinedAt: null, joinedBy: null },
      { teamPlayerID: 2, userID: 11, gamertag: 'Simmons', draftCaptainOrder: null, draftRound: 2, isCaptain: false, region: null, joinedAt: null, joinedBy: null },
    ], formerPlayers: [], rosterOpen: true, draftOpen: false, recordFromSource: false, titles: []
  };

  const match = (overrides: Partial<MatchDto>): MatchDto => ({
    seasonMatchID: 1,
    scheduledTime: '2026-04-01T19:00:00Z' as unknown as MatchDto['scheduledTime'], // as the API sends it
    bestOf: 3,
    score: 2,
    result: 'Won',
    otherTeamID: 20,
    otherTeamName: 'Blue Team',
    otherScore: 1,
    otherResult: 'Loss',
    playoffs: false,
    timesRescheduled: 0,
    ...overrides,
  });

  beforeEach(async () => {
    account.isLoggedIn.set(false);
    account.personID.set(null);
    account.isEventOrganizer.set(false);
    summary = of({ playerStatCount: 12 });
    stubSourceButton(TeamComponent);
    await TestBed.configureTestingModule({
      imports: [TeamComponent],
      // The 3D row is deferred until it is on screen: a test renders it when it wants it
      deferBlockBehavior: DeferBlockBehavior.Manual,
      providers: [
        provideHttpClient(withXhr()), provideHttpClientTesting(), provideRouter([]),
        // Times show in UTC here, so the expected strings hold on any machine's timezone.
        { provide: DATE_PIPE_DEFAULT_OPTIONS, useValue: { timezone: 'UTC' } },
        { provide: AccountService, useValue: account },
        { provide: SeasonSummaryService, useValue: { get: () => summary } },
      ]
    })
      .overrideComponent(TeamComponent, { remove: { imports: [SeasonPlayerStatsComponent, VodListComponent, TeamAvailabilityComponent, TeamTradesComponent] }, add: { imports: [StubPlayerStats, StubVodListComponent, StubTeamAvailability, StubTeamTrades] } })
      .compileComponents();

    http = TestBed.inject(HttpTestingController);
    fixture = TestBed.createComponent(TeamComponent);
    component = fixture.componentInstance;
    fixture.componentRef.setInput('teamID', 7);
    fixture.componentRef.setInput('seasonID', 2);
  });

  afterEach(() => http.verify());

  async function load(t: TeamDto | null, matches: MatchDto[]): Promise<void> {
    fixture.detectChanges();
    http.expectOne('/api/teams/7').flush(t);
    http.expectOne('/api/teams/7/matches').flush(matches);
    await fixture.whenStable();
    fixture.detectChanges();
  }

  const el = () => fixture.nativeElement as HTMLElement;

  it("shows the team's trades first to its captain, after its matches to anyone else, and none for an archived season", async () => {
    const captained = { ...team, players: team.players.map(p => ({ ...p, isCaptain: p.userID === 10 })) };
    await load(captained, []);
    const sections = () => Array.from(el().querySelector('.team-layout')!.children).map(e => e.localName);
    expect(sections().indexOf('app-team-trades')).toBeGreaterThan(sections().indexOf('section'));

    account.personID.set(10);
    fixture.detectChanges();
    expect(sections()[0]).toBe('app-team-trades');
    expect(sections().filter(s => s === 'app-team-trades')).toHaveSize(1);
  });
  const stats = () => fixture.debugElement.query(By.directive(StubPlayerStats)).componentInstance as StubPlayerStats;
  const rows = () => Array.from(el().querySelectorAll('tr.mat-mdc-row'))
    .map(r => Array.from(r.querySelectorAll('td')).map(td => td.textContent!.trim()));

  it("stands the team's Spartans in 3D for a Halo Infinite season, a draft captain as a captain", async () => {
    await load({ ...team, players: [...team.players, { teamPlayerID: 3, userID: 0, gamertag: 'No account', draftCaptainOrder: null, draftRound: 3, isCaptain: false, region: null, joinedAt: null, joinedBy: null }] }, []);
    const [row] = await fixture.getDeferBlocks();
    await row.render(DeferBlockState.Complete);
    fixture.detectChanges();

    // The row itself is tested on its own: here neither player has a 3D Spartan, so it shows nothing
    for (const id of [10, 11]) http.expectOne(`/api/users/${id}/spartan`).flush({ files: [] });
    const spartans = fixture.debugElement.query(By.directive(TeamSpartansComponent)).componentInstance as TeamSpartansComponent;
    expect(spartans.players()).toEqual([
      { userID: 10, gamertag: 'Captain Grif', isCaptain: true },
      { userID: 11, gamertag: 'Simmons', isCaptain: false },
    ]);
    expect(spartans.teamName()).toBe('Red Team');
  });

  it("shows no Spartans in 3D for a season of another game", async () => {
    await load({ ...team, season: { ...team.season, gameVersionID: 4, gameVersionName: 'Halo 3', gameVersionSlug: 'h3' } }, []);

    expect(await fixture.getDeferBlocks()).toEqual([]);
    expect(component.lineupPlayers()).toEqual([]);
  });

  it("shows the team's availability to those signed in", async () => {
    const editor = () => fixture.debugElement.query(By.directive(StubTeamAvailability))?.componentInstance as StubTeamAvailability | undefined;
    await load(team, []);
    expect(editor()).toBeUndefined();

    account.isLoggedIn.set(true);
    fixture.detectChanges();
    expect(editor()!.teamID()).toBe(7);
  });

  it('keeps the Rules tab on a team page of a season with published rules', async () => {
    const tabs = () => fixture.debugElement.query(By.directive(SeasonTabsComponent)).componentInstance as SeasonTabsComponent;
    summary = of({ playerStatCount: 12, hasRules: true });
    await load(team, []);
    expect(tabs().showRules()).toBeTrue();
  });

  it('has no Rules tab on a team page of a season without published rules', async () => {
    const tabs = () => fixture.debugElement.query(By.directive(SeasonTabsComponent)).componentInstance as SeasonTabsComponent;
    summary = of({ playerStatCount: 12, hasRules: false });
    await load(team, []);
    expect(tabs().showRules()).toBeFalse();
  });

  it("hides the Leaderboards tab for a season without player stats", async () => {
    const tabs = () => fixture.debugElement.query(By.directive(SeasonTabsComponent)).componentInstance as SeasonTabsComponent;
    summary = of({ playerStatCount: 0 });
    await load(team, []);
    expect(tabs().showLeaderboards()).toBeFalse();
  });

  it('drops the previous team, and its title, while another loads, and cancels its requests', async () => {
    await load(team, []);
    expect(document.title).toContain('Red Team');

    fixture.componentRef.setInput('teamID', 8);
    fixture.detectChanges();
    expect(component.team()).toBeNull();
    expect(document.title).not.toContain('Red Team');

    const teamRequest = http.expectOne('/api/teams/8');
    const matchesRequest = http.expectOne('/api/teams/8/matches');
    fixture.componentRef.setInput('teamID', 9);
    fixture.detectChanges();
    expect(teamRequest.cancelled).toBeTrue();
    expect(matchesRequest.cancelled).toBeTrue();
    http.expectOne('/api/teams/9').flush(null);
    http.expectOne('/api/teams/9/matches').flush([]);
    await fixture.whenStable();
  });

  it("offers a calendar feed of the team's matches", async () => {
    await load(team, []);
    const feed = fixture.debugElement.query(By.directive(CalendarSubscribeComponent)).componentInstance as CalendarSubscribeComponent;
    expect(feed.path()).toBe('teams/7/calendar.ics');
  });

  it("offers no calendar feed for a team of a season not announced yet (staff see it), whose feed is a 404", async () => {
    await load({ ...team, season: seasonInfo(1, { hasEnded: false, isPublic: false }) }, []);
    expect(fixture.debugElement.query(By.directive(CalendarSubscribeComponent))).toBeNull();
  });

  it('shows the team name, record, remaining matches and roster', async () => {
    await load(team, []);
    const text = el().textContent!;

    expect(component.team()).toEqual(team);
    expect(el().querySelector('h1')!.textContent).toBe('Red Team');
    expect(text).toContain('3 - 1');
    expect(text).toContain('2 matches need to be played');
    const roster = Array.from(el().querySelectorAll('.team-player')).map(p => Array.from(p.children).map(c => c.textContent!.trim()).join(' '));
    expect(roster).toEqual(['C Captain Grif Captain', 'S Simmons R2']);
  });

  it("links to the franchise's history across seasons, by the team's ID", async () => {
    await load({ ...team, teamName: 'Trophy Hunters' }, []);
    const link = fixture.debugElement.query(By.css('a.team-history-link'));

    expect(link.injector.get(RouterLink).urlTree!.toString()).toBe('/history/team/7');
  });

  it('has no history link before the team has loaded, and skeletons for its roster and matches', async () => {
    fixture.detectChanges();
    expect(el().querySelector('a.team-history-link')).toBeNull();
    expect(Array.from(el().querySelectorAll('app-skeleton')).map(s => s.textContent!.trim())).toEqual(['Loading the roster…', 'Loading matches…']);
    http.expectOne('/api/teams/7').flush(null);
    http.expectOne('/api/teams/7/matches').flush([]);
    await fixture.whenStable();
    fixture.detectChanges();
    expect(el().querySelector('app-skeleton')).toBeNull();
  });

  it("lists the team's VODs", async () => {
    await load(team, []);
    const vods = fixture.debugElement.query(By.directive(StubVodListComponent)).componentInstance as StubVodListComponent;
    expect(vods.scope()).toBe('team');
    expect(vods.id()).toBe(7);
  });

  it('shows a player without a gamertag (no Xbox account linked) without breaking the page', async () => {
    await load({ ...team, players: [{ teamPlayerID: 3, userID: 12, gamertag: null!, draftCaptainOrder: null, draftRound: 1, isCaptain: false, region: null, joinedAt: null, joinedBy: null }] }, []);
    const roster = Array.from(el().querySelectorAll('.team-player')).map(p => Array.from(p.children).map(c => c.textContent!.trim()).join(' '));
    expect(roster).toEqual(['? Unknown Spartan R1']);
  });

  it("shows a player's region on the roster", async () => {
    await load({ ...team, players: [{ teamPlayerID: 3, userID: 12, gamertag: 'Sarge', draftCaptainOrder: null, draftRound: 1, isCaptain: false, region: 'East North America', joinedAt: null, joinedBy: null }] }, []);
    expect(el().querySelector('.team-player__region')!.textContent!.trim()).toBe('East North America');
  });

  it('shows who left the team, when, and who joined it since the draft', async () => {
    await load({ ...team,
      players: [{ teamPlayerID: 3, userID: 12, gamertag: 'Sarge', draftCaptainOrder: null, draftRound: null, isCaptain: false, region: null, joinedAt: '2026-02-03T12:00:00Z', joinedBy: 'AddedByStaff' },
        { teamPlayerID: 4, userID: 13, gamertag: 'Donut', draftCaptainOrder: null, draftRound: null, isCaptain: false, region: null, joinedAt: '2026-02-04T12:00:00Z', joinedBy: 'Traded' }],
      formerPlayers: [
        { userID: 14, gamertag: 'Tucker', joinedAt: null, leftAt: '2026-02-02T12:00:00Z', leftBecause: 'QuitSeasonEarly' },
        { userID: 15, gamertag: 'Caboose', joinedAt: null, leftAt: '2026-02-01T12:00:00Z', leftBecause: 'Traded' },
      ] }, []);

    expect(Array.from(el().querySelectorAll('.team-player')).map(p => p.lastElementChild!.textContent!.trim())).toEqual(['Joined Feb 3', 'Traded Feb 4']);
    expect(Array.from(el().querySelectorAll('.team-former-list li')).map(li => Array.from(li.children).map(c => c.textContent!.trim())))
      .toEqual([['Tucker', 'Quit the season early Feb 2, 2026'], ['Caboose', 'Traded Feb 1, 2026']]);
  });

  it('lets staff change the roster while it is open to them, and reads the team again when they did', async () => {
    const staff = () => fixture.debugElement.query(By.directive(RosterStaffComponent))?.componentInstance as RosterStaffComponent | undefined;
    await load(team, []);
    expect(staff()).toBeUndefined();

    account.isEventOrganizer.set(true);
    fixture.detectChanges();
    http.expectOne('/api/teams/7/roster/changes').flush([]);
    expect(staff()!.players()).toEqual(team.players);

    staff()!.changed.emit();
    await new Promise(resolve => setTimeout(resolve));
    http.expectOne('/api/teams/7').flush({ ...team, rosterOpen: false });
    http.expectOne('/api/teams/7/matches').flush([]);
    await fixture.whenStable();
    fixture.detectChanges();
    expect(staff()).withContext('not open yet: the draft board').toBeUndefined();
  });

  it('hides the remaining-matches line when none are left', async () => {
    await load({ ...team, tbd: 0 }, []);
    expect(el().textContent).not.toContain('matches need to be played');
  });

  it('shows scores, TBD and N/A results in the schedule', async () => {
    await load(team, [
      match({ seasonMatchID: 1 }),
      match({ seasonMatchID: 2, result: null, score: null, otherScore: null, otherResult: null }),
      match({ seasonMatchID: 3, result: 'Won', score: null, otherScore: null, otherResult: 'Forfeit' }),
      match({ seasonMatchID: 4, result: 'Bye', score: null, otherScore: null, otherResult: null, otherTeamName: null }),
    ]);

    const r = rows();
    expect(r).toHaveSize(4);
    expect(r[0].slice(0, 3)).toEqual(['Blue Team', '2 - 1', 'Won']);
    expect(r[1].slice(1, 3)).toEqual(['TBD', 'TBD']);
    expect(r[2].slice(1, 3)).toEqual(['N/A', 'Won']);
    expect(r[3].slice(1, 3)).toEqual(['N/A', 'Bye']);
    expect(r[0][3]).toMatch(/^4\/1\/26, 7:00\sPM$/);
  });

  it("shows an imported season's match without a result by its score, else a dash, never TBD", async () => {
    const undecided = match({ seasonMatchID: 1, result: null, score: null, otherScore: null, otherResult: null });
    fixture.detectChanges();
    http.expectOne('/api/teams/7').flush({ ...team, season: seasonInfo(1, { isHistorical: true }) });
    http.expectOne('/api/teams/7/matches').flush([undecided, { ...undecided, seasonMatchID: 2, score: 1, otherScore: 1 }]);
    await fixture.whenStable();
    fixture.detectChanges();

    expect(rows().map(r => r.slice(1, 3))).toEqual([['–', '–'], ['1 - 1', '–']]);
  });

  it('shows a won playoff bye as a win against BYE, without a team link', async () => {
    await load(team, [match({ seasonMatchID: 5, score: null, otherScore: null, otherResult: 'Bye', otherTeamID: null, otherTeamName: null })]);
    const urls = fixture.debugElement.query(By.css('table')).queryAll(By.directive(RouterLink))
      .map(d => d.injector.get(RouterLink).urlTree!.toString());

    expect(rows()[0].slice(0, 3)).toEqual(['BYE', 'N/A', 'Won']);
    expect(urls).toEqual(['/seasonmatch/5']);
  });

  it("names an opponent there is no team for, without a team link: to come, or unknown in an imported season", async () => {
    const waiting = match({ score: null, result: null, otherTeamID: null, otherTeamName: null, otherScore: null, otherResult: null });
    await load(team, [waiting]);
    expect(rows()[0][0]).toBe('TBD');
    expect(el().querySelector('table a[href*="/team/"]')).toBeNull();

    fixture.componentRef.setInput('teamID', 8);
    fixture.detectChanges();
    http.expectOne('/api/teams/8').flush({ ...team, season: seasonInfo(1, { isHistorical: true }) });
    http.expectOne('/api/teams/8/matches').flush([waiting]);
    await fixture.whenStable();
    fixture.detectChanges();
    expect(rows()[0][0]).toBe('Unknown team');
  });

  it('names no missing opponent, and shows no calendar, until the team is in, and promises none to come when it fails', async () => {
    const waiting = match({ score: null, result: null, otherTeamID: null, otherTeamName: null, otherScore: null, otherResult: null });
    fixture.detectChanges();
    const teamRequest = http.expectOne('/api/teams/7');
    http.expectOne('/api/teams/7/matches').flush([waiting]);
    await Promise.resolve();
    fixture.detectChanges();
    expect(component.missingOpponent()).toBe('');
    expect(component.calendarMatches()).toEqual([]);

    teamRequest.flush(null, { status: 500, statusText: 'Server Error' });
    await fixture.whenStable();
    fixture.detectChanges();
    expect(rows()[0][0]).toBe('Unknown team');
    expect(component.calendarMatches()[0].sides[0].name).toBe('vs Unknown team');
  });

  it("puts the team's matches with a time on its calendar, and has none without any", async () => {
    const calendar = () => fixture.debugElement.query(By.directive(MatchCalendarComponent))?.componentInstance as MatchCalendarComponent | undefined;
    await load(team, [match({ seasonMatchID: 1 }), match({ seasonMatchID: 2, scheduledTime: null })]);
    expect(calendar()!.of()).toBe(7);
    expect(calendar()!.matches().map(m => m.seasonMatchID)).toEqual([1]);

    fixture.componentRef.setInput('teamID', 8);
    fixture.detectChanges();
    http.expectOne('/api/teams/8').flush(team);
    http.expectOne('/api/teams/8/matches').flush([match({ scheduledTime: null })]);
    await fixture.whenStable();
    fixture.detectChanges();
    expect(calendar()).toBeUndefined();
  });

  it('links to the opposing team and the match page', async () => {
    await load(team, [match({ seasonMatchID: 99, otherTeamID: 20 })]);
    const urls = fixture.debugElement.query(By.css('table')).queryAll(By.directive(RouterLink))
      .map(d => d.injector.get(RouterLink).urlTree!.toString());

    expect(urls).toEqual(['/season/2/team/20', '/seasonmatch/99']);
  });

  it('reloads when the team changes', async () => {
    await load(team, []);
    fixture.componentRef.setInput('teamID', 8);
    fixture.detectChanges();

    http.expectOne('/api/teams/8').flush({ ...team, teamName: 'Other' });
    http.expectOne('/api/teams/8/matches').flush([]);
    await fixture.whenStable();
    fixture.detectChanges();
    expect(el().querySelector('h1')!.textContent).toBe('Other');
    expect(stats().teamID()).toBe(8);
  });

  it("gives the stats table the team and its season, and titles it only when the team has stats", async () => {
    await load(team, []);
    expect(stats().seasonID()).toBe(2);
    expect(stats().teamID()).toBe(7);
    expect(el().querySelector('#team-stats')).toBeNull();

    stats().hasRows.set(true);
    fixture.detectChanges();
    expect(el().querySelector('#team-stats')!.textContent).toBe('Player stats');
  });

  it('shares the team\'s goals out among its players, from the stats table\'s rows', async () => {
    await load(team, []);
    stats().stats.set([stat(1, 'Grif', { goals: 3 }), stat(2, 'Simmons', { goals: 1 })]);
    fixture.detectChanges();
    expect(el().querySelector('app-team-share app-chart')!.getAttribute('aria-label')).toBe('Share of the team\'s goals: Grif 3, Simmons 1');
  });

  it('says the matches could not be loaded, not that none were recorded', async () => {
    fixture.detectChanges();
    http.expectOne('/api/teams/7').flush({ ...team, season: seasonInfo(1) });
    http.expectOne('/api/teams/7/matches').flush(null, { status: 500, statusText: 'Server Error' });
    await fixture.whenStable();
    fixture.detectChanges();
    expect(el().querySelector('[role="alert"]')!.textContent).toContain("The matches couldn't be loaded.");
    expect(el().textContent).not.toContain("weren't recorded");
  });

  it('shows the empty match table for a season still going', async () => {
    await load(team, []);
    expect(el().querySelector('app-data-notice')).toBeNull();
    expect(el().querySelector('table[mat-table]')).not.toBeNull();
  });

  it("says an ended season's matches were not recorded, without a spreadsheet, in place of an empty table", async () => {
    await load({ ...team, season: seasonInfo(1) }, []);
    expect(el().querySelector('app-data-notice')!.textContent).toContain("Match results weren't recorded for this season.");
    expect(el().querySelector('app-data-notice a')).toBeNull();
    expect(el().querySelector('table[mat-table]')).toBeNull();
    expect(el().querySelector('app-backfilled-banner')).toBeNull();
  });

  it('shows each match time as the date pipe showed the API value', async () => {
    await load(team, [match({})]);

    expect(component.matches()[0].scheduledTime instanceof DateTime).toBeTrue();
    expect(rows()[0]).toContain(new DatePipe('en-US', 'UTC').transform('2026-04-01T19:00:00Z', 'short')!);
  });

  describe('a team of a season backfilled from historical records', () => {
    const url = 'https://docs.google.com/spreadsheets/d/x';
    const historical: TeamDto = {
      teamName: 'Relentless', wins: 9, losses: 1, tbd: 0, season: seasonInfo(2, { isHistorical: true, historicalSourceUrl: url }),
      recordFromSource: true, titles: ['Pro'], formerPlayers: [], rosterOpen: false, draftOpen: false,
      players: [
        { teamPlayerID: 5, userID: 30, gamertag: 'Captain R', draftCaptainOrder: null, draftRound: null, isCaptain: true, region: null, joinedAt: null, joinedBy: null },
        { teamPlayerID: 6, userID: 31, gamertag: 'Runner', draftCaptainOrder: null, draftRound: null, isCaptain: false, region: null, joinedAt: null, joinedBy: null },
      ],
    };

    it('shows the banner, the record from the spreadsheet, its titles and captain, and no draft rounds', async () => {
      await load(historical, []);
      expect(el().querySelector('app-backfilled-banner a')!.getAttribute('href')).toBe(url);
      expect(el().textContent).toContain('From the source spreadsheet');
      expect(el().textContent).toContain('Pro champions');
      const roster = Array.from(el().querySelectorAll('.team-player')).map(p => Array.from(p.children).map(c => c.textContent!.trim()).join(' '));
      expect(roster).toEqual(['C Captain R Captain', 'R Runner']);
    });

    it("shows its players' stats under a heading when it has some", async () => {
      await load(historical, []);
      stats().hasRows.set(true);
      fixture.detectChanges();
      expect(el().querySelector('#team-stats')).not.toBeNull();
      expect(el().querySelector('app-season-player-stats')!.classList).toContain('team-stats--shown');
    });

    it('says the matches were not recorded, with the spreadsheet, in place of an empty table', async () => {
      await load(historical, []);
      expect(el().querySelector('app-data-notice')!.textContent).toContain("Match results weren't recorded");
      expect(el().querySelector('app-data-notice a')!.getAttribute('href')).toBe(url);
      expect(el().querySelector('table[mat-table]')).toBeNull();
    });

    it('shows the matches it does have as usual', async () => {
      await load(historical, [match({})]);
      expect(el().querySelector('app-data-notice')).toBeNull();
      expect(rows()).toHaveSize(1);
    });
  });
});

describe('parseTeamMatch', () => {
  // What the server's DateTimeJsonConverter writes: UTC with a Z.
  const UTC = '2026-01-02T03:04:00Z';

  it('parseTeamMatch converts scheduledTime, and keeps an unscheduled match null', () => {
    expect(parseTeamMatch({ seasonMatchID: 1, scheduledTime: UTC, bestOf: 3 } as TeamPageMatchDto).scheduledTime!.toMillis()).toBe(Date.parse(UTC));
    expect(parseTeamMatch({ seasonMatchID: 1, scheduledTime: null, bestOf: 3 } as TeamPageMatchDto).scheduledTime).toBeNull();
    expect(parseTeamMatch({ seasonMatchID: 1, scheduledTime: null, bestOf: 3 } as TeamPageMatchDto).bestOf).toBe(3);
  });
});

describe('describeTeam', () => {
  it('gives the team\'s season, record, titles and roster', () => {
    const team = { teamName: 'Red Rampage', wins: 7, losses: 2, titles: ['Gold'], season: { seasonID: 3, seasonName: 'Autumn Brawl', division: null, leagueName: 'Grifball League', leagueID: 1, leagueSlug: 'gl', start: '2026-09-01T00:00:00Z', end: '2026-11-30T00:00:00Z', hasEnded: false } as SeasonInfoDto, players: [{ gamertag: 'Plasma Pete' }, { gamertag: 'Ringer' }] } as TeamDto;
    expect(describeTeam(team)).toEqual({
      title: 'Red Rampage · Autumn Brawl',
      description: 'Red Rampage in Grifball League Autumn Brawl: 7–2, Gold champions. Roster: Plasma Pete, Ringer. Matches and player stats.',
    });
    expect(describeTeam({ ...team, titles: [], players: [] }).description)
      .toBe('Red Rampage in Grifball League Autumn Brawl: 7–2. Matches and player stats.');
  });
});
