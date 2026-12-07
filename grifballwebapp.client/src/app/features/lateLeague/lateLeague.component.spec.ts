import { ComponentFixture, TestBed } from '@angular/core/testing';
import { provideHttpClient, withXhr } from '@angular/common/http';
import { LateLeagueActivityComponent } from './lateLeagueActivity/lateLeagueActivity.component';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { provideRouter } from '@angular/router';
import { Component, input, signal } from '@angular/core';
import { LateLeagueComponent } from './lateLeague.component';
import { LateLeagueQueueComponent } from './lateLeagueQueue/lateLeagueQueue.component';
import { LateLeagueLowPriorityComponent } from './lateLeagueLowPriority/lateLeagueLowPriority.component';
import { LateLeagueStaffMatchesComponent } from './lateLeagueStaffMatches/lateLeagueStaffMatches.component';
import { LateLeagueStaffQueueComponent } from './lateLeagueStaffQueue/lateLeagueStaffQueue.component';
import { LateLeaguePlayerToolsComponent } from './lateLeaguePlayerTools/lateLeaguePlayerTools.component';
import { AccountService } from '@core/auth/account.service';
import { LateLeagueEventsComponent } from './lateLeagueEvents/lateLeagueEvents.component';
import type { MatchmakingLadderRankDto, MatchmakingPlayerStatDto, MatchmakingQueueDto, MatchmakingSeasonDto } from '@api/models';
import { stubSourceButton } from '@shared/testing/stubSourceButton';

/** The events section has its own specs: here it is left out, with its request. */
@Component({ selector: 'app-late-league-events', template: '' })
class LateLeagueEventsStubComponent {}

/** The queue has its own specs: here it is left out, with its requests and hub connection. */
@Component({ selector: 'app-late-league-queue', template: '' })
class LateLeagueQueueStubComponent {
  readonly showLink = input(true);
}

/** Low priority has its own specs: here only whether the page shows it. */
@Component({ selector: 'app-late-league-low-priority', template: '<p class="low-priority-stub">Low priority</p>' })
class LateLeagueLowPriorityStubComponent {}

/** The staff's other panels have their own specs: here only whether the page shows them. */
@Component({ selector: 'app-late-league-staff-matches', template: '<p class="staff-matches-stub">Matches</p>' })
class LateLeagueStaffMatchesStubComponent {}

@Component({ selector: 'app-late-league-staff-queue', template: '<p class="staff-queue-stub">Queue</p>' })
class LateLeagueStaffQueueStubComponent {}

@Component({ selector: 'app-late-league-player-tools', template: '<p class="player-tools-stub">Players</p>' })
class LateLeaguePlayerToolsStubComponent {}

@Component({ selector: 'app-late-league-activity', template: '<p class="activity-stub">Activity</p>' })
class LateLeagueActivityStubComponent {}

describe('LateLeagueComponent', () => {
  const staff = signal(false);
  let fixture: ComponentFixture<LateLeagueComponent>;
  let http: HttpTestingController;
  const season = (id: number, overrides: Partial<MatchmakingSeasonDto> = {}): MatchmakingSeasonDto => ({
    matchmakingSeasonID: id, name: `Late League Season ${id} (Halo 3)`, gameVersionID: 1, gameVersionName: 'Halo 3', gameVersionSlug: 'halo3',
    startsAt: '2020-03-01T00:00:00Z', endsAt: '2020-09-30T00:00:00Z', gameCount: 40, playerCount: 12, ladderCount: 0, isHistorical: true,
    historicalSourceUrl: 'https://docs.google.com/spreadsheets/d/x', ...overrides,
  });
  const player = (userID: number, gamertag: string, overrides: Partial<MatchmakingPlayerStatDto> = {}): MatchmakingPlayerStatDto => ({
    matchmakingSeasonID: 8, matchmakingSeasonName: 'Late League Season 8 (Halo 3)', userID, gamertag, gameVersionID: 1, gameVersionName: 'Halo 3',
    gameVersionSlug: 'halo3', source: 'Matches', gamesPlayed: 10, gamesDecidedByVote: 0, wins: 6, losses: 4, winPercent: 60, goals: 12, kills: 50, deaths: 40, assists: 5,
    kdRatio: 1.25, kdSpread: 10, carrierKills: 7, ...overrides,
  });

  /** The signed-in user (null: signed out). */
  const me = signal<number | null>(null);
  const el = () => fixture.nativeElement as HTMLElement;
  const rows = () => Array.from(el().querySelectorAll('tbody tr')).map(r => Array.from(r.querySelectorAll('td')).map(td => td.textContent!.trim()));

  beforeEach(() => {
    stubSourceButton(LateLeagueComponent);
    staff.set(false);
    me.set(null);
    TestBed.configureTestingModule({ providers: [provideHttpClient(withXhr()), provideHttpClientTesting(), provideRouter([]),
      { provide: AccountService, useValue: { isEventOrganizer: staff, isSysAdmin: signal(false), personID: me } }] });
    TestBed.overrideComponent(LateLeagueComponent, {
      remove: { imports: [LateLeagueQueueComponent, LateLeagueLowPriorityComponent, LateLeagueEventsComponent, LateLeagueStaffMatchesComponent, LateLeagueStaffQueueComponent, LateLeaguePlayerToolsComponent, LateLeagueActivityComponent] },
      add: { imports: [LateLeagueQueueStubComponent, LateLeagueLowPriorityStubComponent, LateLeagueEventsStubComponent, LateLeagueStaffMatchesStubComponent, LateLeagueStaffQueueStubComponent, LateLeaguePlayerToolsStubComponent, LateLeagueActivityStubComponent] },
    });
    http = TestBed.inject(HttpTestingController);
    fixture = TestBed.createComponent(LateLeagueComponent);
  });

  afterEach(() => http.verify());

  /** Answers the overview's two requests, then waits for the page (the resource takes its answer a microtask later). */
  const lists = async (queue: MatchmakingQueueDto | null, seasons: MatchmakingSeasonDto[] | null, fail = { queue: false, seasons: false }) => {
    const error = { status: 500, statusText: 'Server Error' };
    const q = http.expectOne('/api/late-league/queue');
    if (fail.queue) q.flush('no', error); else q.flush(queue);
    const s = http.expectOne('/api/late-league/seasons');
    if (fail.seasons) s.flush('no', error); else s.flush(seasons);
    await fixture.whenStable();
  };
  const section = (id: string) => el().querySelector(`[aria-labelledby="${id}"]`)!;
  const sectionRows = (id: string) => Array.from(section(id).querySelectorAll('tbody tr')).map(r => Array.from(r.querySelectorAll('td')).map(td => td.textContent!.trim()));

  it('leads with the current Late League players, then the archive\'s seasons, each linking to its page', async () => {
    fixture.detectChanges();
    await lists(
      { gameCount: 25, voteDecidedGameCount: 0, players: [player(3, 'Queue Regular', { matchmakingSeasonID: null, matchmakingSeasonName: null, gameVersionName: 'Halo Infinite' })] },
      [season(8), season(7, { gameVersionName: null, gameCount: 0, playerCount: 9, ladderCount: 31 })]);

    expect(el().querySelector('h1')!.textContent!.trim()).toBe('Late League');
    expect(Array.from(el().querySelectorAll('h2')).map(h => h.textContent!.trim())).toEqual(['Current Late League', 'Past seasons']);
    expect(section('late-league-queue').querySelector('.facts')!.textContent).toContain('25 games played');
    // No season shown: no ladder to chart
    expect(fixture.componentInstance.ladderChart()).toBeNull();
    // Its nights over the last weeks, as a chart
    expect(section('late-league-queue').querySelector('.activity-stub')).not.toBeNull();
    expect(sectionRows('late-league-queue')).toEqual([['1', 'Queue Regular', 'Halo Infinite', '10', '6-4', '60%', '12', '50', '40', '+10', '1.25', '7', 'Games']]);
    expect(sectionRows('late-league-seasons')).toEqual([
      ['Late League Season 8 (Halo 3)', 'Halo 3', 'Mar 2020 – Sep 2020', '40', '12', '0'],
      ['Late League Season 7 (Halo 3)', '-', 'Mar 2020 – Sep 2020', '0', '9', '31'],
    ]);
    expect(section('late-league-seasons').querySelector('tbody a')!.getAttribute('href')).toBe('/late-league/8');
  });

  it('counts games decided by vote, and says they have no box score', async () => {
    fixture.detectChanges();
    await lists(
      {
        gameCount: 25, voteDecidedGameCount: 3, players: [
          player(3, 'Queue Regular', { matchmakingSeasonID: null, gamesDecidedByVote: 2 }),
          player(4, 'Halo Only', { matchmakingSeasonID: null }),
        ],
      },
      []);

    const facts = section('late-league-queue').querySelector('.facts')!.textContent!;
    expect(facts).toContain('25 games played');
    expect(facts).toContain('3 decided by vote or staff');
    expect(sectionRows('late-league-queue').map(r => r[3])).toEqual(['10 (2 by vote or staff)', '10']);
    expect(section('late-league-queue').querySelector('.vote-note')!.textContent).toContain('no box score');
  });

  it('leaves the vote note out when no game was decided by vote', async () => {
    fixture.detectChanges();
    await lists({ gameCount: 25, voteDecidedGameCount: 0, players: [player(3, 'Queue Regular', { matchmakingSeasonID: null })] }, []);
    expect(section('late-league-queue').querySelector('.vote-note')).toBeNull();
    expect(section('late-league-queue').querySelector('.facts')!.textContent).not.toContain('decided by vote');
  });

  it('shows the Late League queue to join on its own page, without the link back to it', async () => {
    fixture.detectChanges();
    await lists({ gameCount: 0, voteDecidedGameCount: 0, players: [] }, []);
    const queue = el().querySelector('app-late-league-queue');
    expect(queue).not.toBeNull();
    expect(fixture.debugElement.query(d => d.name === 'app-late-league-queue').componentInstance.showLink()).toBeFalse();
  });

  it('holds the stats and the archive with skeletons until they arrive', async () => {
    fixture.detectChanges();
    expect(section('late-league-queue').querySelector('app-skeleton')).not.toBeNull();
    expect(section('late-league-seasons').querySelector('app-skeleton')).not.toBeNull();
    await lists({ gameCount: 0, voteDecidedGameCount: 0, players: [] }, []);
    expect(el().querySelector('section app-skeleton')).toBeNull();
  });

  it('says when the queue or the archive has nothing yet', async () => {
    fixture.detectChanges();
    await lists({ gameCount: 0, voteDecidedGameCount: 0, players: [] }, []);
    expect(section('late-league-queue').textContent).toContain('No Late League games have been reported yet.');
    expect(section('late-league-seasons').textContent).toContain('No Late League seasons from the archive.');
  });

  it('shows what loaded when the other part cannot be', async () => {
    fixture.detectChanges();
    await lists(null, [season(8)], { queue: true, seasons: false });
    expect(section('late-league-queue').textContent).toContain('The current Late League stats couldn\'t be loaded.');
    expect(sectionRows('late-league-seasons')).toHaveSize(1);

    const other = TestBed.createComponent(LateLeagueComponent);
    other.detectChanges();
    http.expectOne('/api/late-league/queue').flush({ gameCount: 0, voteDecidedGameCount: 0, players: [] });
    http.expectOne('/api/late-league/seasons').flush('no', { status: 500, statusText: 'Server Error' });
    await other.whenStable();
    expect((other.nativeElement as HTMLElement).textContent).toContain('The past seasons couldn\'t be loaded.');
  });

  it('shows a season\'s players, linked to their profiles, and where each line comes from', async () => {
    fixture.componentRef.setInput('matchmakingSeasonID', '8');
    fixture.detectChanges();
    http.expectOne('/api/late-league/seasons/8').flush({
      season: season(8),
      players: [player(1, 'Alpha One'), player(2, 'Bravo Two', { source: 'Recorded', winPercent: null, kdRatio: null, kdSpread: -3 })],
      ladder: [],
    });
    await fixture.whenStable();

    expect(el().querySelector('h1')!.textContent!.trim()).toBe('Late League Season 8 (Halo 3)');
    expect(el().querySelector('.facts')!.textContent).toContain('40 games');
    expect(el().querySelector<HTMLAnchorElement>('.facts a')!.href).toBe('https://docs.google.com/spreadsheets/d/x');
    expect(rows()).toEqual([
      ['1', 'Alpha One', 'Halo 3', '10', '6-4', '60%', '12', '50', '40', '+10', '1.25', '7', 'Games'],
      ['2', 'Bravo Two', 'Halo 3', '10', '6-4', '-', '12', '50', '40', '-3', '-', '7', 'Sheet'],
    ]);
    expect(el().querySelector('tbody a')!.getAttribute('href')).toBe('/profile/1');
    expect(el().querySelector('.back')!.getAttribute('href')).toBe('/late-league');
  });

  it('shows a past season\'s ladder: each player\'s place, league, LP, streak, MMR, record and division', async () => {
    const rank = (userID: number, gamertag: string, overrides: Partial<MatchmakingLadderRankDto> = {}): MatchmakingLadderRankDto => ({
      userID, gamertag, position: null, division: null, league: null, rank: null, leaguePoints: null, streak: null, mmr: null, wins: null, losses: null, ...overrides,
    });
    fixture.componentRef.setInput('matchmakingSeasonID', '2');
    fixture.detectChanges();
    http.expectOne('/api/late-league/seasons/2').flush({
      season: season(2, { gameCount: 0, playerCount: 0, ladderCount: 5 }),
      players: [],
      ladder: [
        rank(5, 'Ladder Top', { position: 1, division: '2', league: 'Diamond', rank: 3, leaguePoints: 5, streak: 3, mmr: 550, wins: 12, losses: 4 }),
        rank(6, 'Second Place', { position: 2, division: '200', league: 'Masters 3', rank: 3, leaguePoints: 56, streak: -2, mmr: 850 }),
        rank(7, 'Placed Player', { position: 3, league: 'Placements (1/3)', streak: 0, losses: 1 }),
        rank(8, 'Only Finished', { rank: 4 }),
        rank(9, 'Nothing Given'),
      ],
    });
    await fixture.whenStable();

    expect(el().textContent).toContain('No player stats were recorded for this season.');
    expect(section('late-league-ladder').querySelector('h2')!.textContent!.trim()).toBe('Ladder');
    expect(sectionRows('late-league-ladder')).toEqual([
      ['1', 'Ladder Top', 'Diamond 3', '5', '+3', '550', '12-4', '2'],
      ['2', 'Second Place', 'Masters 3', '56', '-2', '850', '-', '200'],
      ['3', 'Placed Player', 'Placements (1/3)', '-', '0', '-', '0-1', '-'],
      ['-', 'Only Finished', '4', '-', '-', '-', '-', '-'],
      ['-', 'Nothing Given', '-', '-', '-', '-', '-', '-'],
    ]);
    expect(section('late-league-ladder').querySelector('tbody a')!.getAttribute('href')).toBe('/profile/5');
  });

  it('charts the ladder by league, lowest first, marking the signed-in player\'s league', async () => {
    const rank = (userID: number, league: string, mmr: number): MatchmakingLadderRankDto => ({
      userID, gamertag: `P${userID}`, position: null, division: null, league, rank: null, leaguePoints: null, streak: null, mmr, wins: null, losses: null,
    });
    me.set(6);
    fixture.componentRef.setInput('matchmakingSeasonID', '2');
    fixture.detectChanges();
    http.expectOne('/api/late-league/seasons/2').flush({
      season: season(2, { gameCount: 0, playerCount: 0, ladderCount: 3 }),
      players: [],
      ladder: [rank(5, 'Diamond', 1500), rank(6, 'Gold 2', 1100), rank(7, 'Gold 1', 1200)],
    });
    await fixture.whenStable();
    fixture.detectChanges();
    expect(fixture.componentInstance.tiers().map(t => t.tier)).toEqual(['Gold', 'Diamond']);

    expect(section('late-league-ladder').querySelector('app-chart')!.getAttribute('aria-label'))
      .toBe('Players by league on the ladder, lowest first: Gold 2, Diamond 1. You finished in Gold.');
  });

  it('leaves the ladder out of a season that has none', async () => {
    fixture.componentRef.setInput('matchmakingSeasonID', '8');
    fixture.detectChanges();
    http.expectOne('/api/late-league/seasons/8').flush({ season: season(8), players: [player(1, 'Alpha One')], ladder: [] });
    await fixture.whenStable();
    expect(el().querySelector('[aria-labelledby="late-league-ladder"]')).toBeNull();
  });

  it('says when a season has no players, or cannot be loaded', async () => {
    fixture.componentRef.setInput('matchmakingSeasonID', '8');
    fixture.detectChanges();
    http.expectOne('/api/late-league/seasons/8').flush({ season: season(8, { gameVersionName: null, historicalSourceUrl: null }), players: [], ladder: [] });
    await fixture.whenStable();
    expect(el().textContent).toContain('No player stats were recorded for this season.');
    expect(el().querySelector('.facts a')).toBeNull();

    fixture.componentRef.setInput('matchmakingSeasonID', '9');
    fixture.detectChanges();
    http.expectOne('/api/late-league/seasons/9').flush('gone', { status: 404, statusText: 'Not Found' });
    await fixture.whenStable();
    expect(el().textContent).toContain('That Late League season couldn\'t be loaded.');
  });

  it('shows the staff panels (matches, queue, players, low priority) to the staff alone', async () => {
    const panels = ['.staff-matches-stub', '.staff-queue-stub', '.player-tools-stub', '.low-priority-stub'];
    fixture.detectChanges();
    await lists({ gameCount: 0, voteDecidedGameCount: 0, players: [] }, []);
    expect(panels.filter(p => el().querySelector(p))).toEqual([]);
    staff.set(true);
    fixture.detectChanges();
    expect(panels.filter(p => el().querySelector(p))).toEqual(panels);
  });
});
