import { ComponentFixture, TestBed } from '@angular/core/testing';
import { provideHttpClient, withXhr } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import type { HttpRequest } from '@angular/common/http';
import { provideRouter } from '@angular/router';
import { LeaderboardsComponent } from './leaderboards.component';
import { By } from '@angular/platform-browser';
import type { LeaderboardsDto } from '@api/models';
import type { LeaderboardFilter, PlayerAllTimeRankDto } from '@api/models';
import { PlayerSearchComponent } from './playerSearch/playerSearch.component';
import { SEARCH_DEBOUNCE_MS } from './playerSearch/playerSearch.store';

describe('LeaderboardsComponent', () => {
  let fixture: ComponentFixture<LeaderboardsComponent>;
  let http: HttpTestingController;
  const leader = (userID: number, gamertag: string, statValue: number, perGame: number | null = 1.5) =>
    ({ rank: 1, userID, gamertag, statValue, gamesPlayed: 30, gamesDecidedByVote: 0, perGame, seasonsCount: 3, gameVersionName: null, secondaryStat: null });
  const boards: LeaderboardsDto = {
    ringLeaders: [{ rank: 1, userID: 1, gamertag: 'Legendary', ringsCount: 5, titles: [{ seasonID: 11, seasonName: 'Summer League 2011', tier: 'Pro', teamID: 40 }, { seasonID: 12, seasonName: 'Winter League 2012', tier: 'Pro', teamID: 41 }] }],
    dynasties: [{ rank: 1, teamName: 'Relentless', latestTeamID: 40, latestSeasonID: 10, championshipsCount: 4, seasonsActive: 6, titles: [{ seasonID: 11, seasonName: 'Summer League 2011', tier: 'Pro', teamID: 40 }] }],
    goalLeaders: [leader(1, 'Legendary', 120)],
    killLeaders: [leader(2, 'Killer', 500)],
    gamesPlayedLeaders: [leader(3, 'Ironman', 300, null)],
    carrierStopLeaders: [leader(4, 'Wall', 45)],
  };

  beforeEach(() => {
    TestBed.configureTestingModule({ providers: [provideHttpClient(withXhr()), provideHttpClientTesting(), provideRouter([])] });
    http = TestBed.inject(HttpTestingController);
    fixture = TestBed.createComponent(LeaderboardsComponent);
    fixture.detectChanges();
  });

  afterEach(() => http.verify());

  const el = () => fixture.nativeElement as HTMLElement;
  const card = (id: string) => el().querySelector(`#alltime-${id}`)!;
  const asks = (formats: string[] | null) => (r: HttpRequest<unknown>) => JSON.stringify(r.params.getAll('formats')) === JSON.stringify(formats);
  const expectBoards = (formats: string[] | null = null) => http.expectOne(r => r.url === '/api/leaderboards' && asks(formats)(r));
  const openFormats = () => {
    el().querySelector<HTMLElement>('mat-select .mat-mdc-select-trigger')!.click();
    fixture.detectChanges();
  };
  const option = (label: string) => Array.from(document.querySelectorAll<HTMLElement>('mat-option')).find(o => o.textContent!.trim() === label)!;
  const toggleFormat = (label: string) => {
    option(label).click();
    fixture.detectChanges();
  };
  const formatsText = () => el().querySelector('mat-select .mat-mdc-select-value')!.textContent!.trim();

  it('shows all 6 boards as cards on one page, linking players, dynasties, and titles', () => {
    expectBoards().flush(boards);
    fixture.detectChanges();

    expect(Array.from(el().querySelectorAll('.alltime-card__title')).map(h => h.textContent!.trim())).toEqual([
      'Championships', 'Dynasties', 'Goals', 'Kills', 'Games played', 'Carrier stops',
    ]);

    const rings = card('rings');
    expect(rings.querySelector('.alltime-row')!.textContent).toContain('Legendary');
    expect(rings.querySelector('.board__entity')!.getAttribute('href')).toBe('/profile/1');
    expect(rings.querySelector('.board__entity')!.getAttribute('title')).toBe('Legendary');
    expect([...rings.querySelectorAll('.board__titles a')].map(a => a.getAttribute('href'))).toEqual(['/season/11', '/season/12']);

    const dynasties = card('dynasties');
    expect(dynasties.querySelector('.board__entity')!.getAttribute('href')).toBe('/history/team/40');
    expect(dynasties.querySelector('.board__entity')!.getAttribute('title')).toBe('Relentless');
    expect(dynasties.querySelector('.board__titles a')!.getAttribute('href')).toBe('/season/11/team/40');
    expect(dynasties.textContent).toContain('6 seasons');

    expect(card('kills').textContent).toContain('500');
    expect(card('kills').textContent).toContain('1.50 / G');
    expect(card('goals').textContent).toContain('120');
    expect(card('stops').textContent).toContain('45');
    expect(card('games').textContent).toContain('300');
    expect(card('games').textContent).not.toContain('/ G');
  });

  it('caps each all-time card at Top 50', () => {
    const many = Array.from({ length: 65 }, (_, i) => leader(i + 1, `Player${i + 1}`, 200 - i));
    expectBoards().flush({ ...boards, goalLeaders: many });
    fixture.detectChanges();

    expect(card('goals').querySelectorAll('.alltime-row')).toHaveSize(50);
    expect(card('goals').querySelector('.alltime-card__head')!.textContent).toContain('Top 50');
  });

  it('offers the formats on the page, all chosen to start, and counts any chosen', async () => {
    expectBoards().flush(boards);
    fixture.detectChanges();
    await fixture.whenStable();
    fixture.detectChanges();
    expect(el().querySelector('mat-form-field mat-label')!.textContent!.trim()).toBe('Format');
    expect(formatsText()).toBe('All formats');

    openFormats();
    expect(Array.from(document.querySelectorAll('mat-option')).map(o => o.textContent!.trim())).toEqual(['League season', 'Tournament', 'Late League']);
    expect(Array.from(document.querySelectorAll('mat-option')).map(o => o.getAttribute('aria-selected'))).toEqual(['true', 'true', 'true']);

    toggleFormat('League season');
    expectBoards(['Tournament', 'LateLeague']).flush(boards);
    expect(formatsText()).toBe('Tournament, Late League');
    toggleFormat('Late League');
    expectBoards(['Tournament']).flush({ ...boards, goalLeaders: [leader(9, 'Bracket King', 42)] });
    fixture.detectChanges();
    expect(card('goals').textContent).toContain('Bracket King');
    expect(formatsText()).toBe('Tournament');
  });

  it('counts every format again once none is chosen, and shows the boards last asked for', async () => {
    expectBoards().flush(boards);
    fixture.componentInstance.setFormats(['Tournament']);
    const older = expectBoards(['Tournament']);
    fixture.componentInstance.setFormats([]);
    expect(older.cancelled).toBeTrue();
    expectBoards().flush(boards);
    fixture.detectChanges();
    await fixture.whenStable();
    fixture.detectChanges();
    expect(fixture.componentInstance.formats()).toEqual(['LeagueSeason', 'Tournament', 'LateLeague']);
    expect(formatsText()).toBe('All formats');
  });

  it('keeps the formats in the select\'s order, whatever order they were chosen in', () => {
    expectBoards().flush(boards);
    fixture.componentInstance.setFormats(['LateLeague', 'LeagueSeason']);
    expectBoards(['LeagueSeason', 'LateLeague']).flush(boards);
    fixture.detectChanges();
    expect(formatsText()).toBe('League season, Late League');
  });

  it('says how many of the games played were decided by vote next to a figure per game, which leaves them out', () => {
    expectBoards().flush({
      ...boards,
      killLeaders: [{ ...leader(2, 'Killer', 500), gamesDecidedByVote: 1 }, leader(5, 'Boxed', 400)],
      gamesPlayedLeaders: [{ ...leader(3, 'Ironman', 30, null), gamesDecidedByVote: 1 }],
    });
    fixture.detectChanges();
    expect(card('kills').textContent).toContain('30 GP (1 by vote)');
    expect(card('games').textContent).not.toContain('(1 by vote)');
  });

  it('holds the board with a skeleton until the boards arrive', () => {
    fixture.detectChanges();
    expect(el().querySelector('app-skeleton')!.textContent!.trim()).toBe('Loading the leaderboards…');
    expectBoards().flush(boards);
    fixture.detectChanges();
    expect(el().querySelector('app-skeleton')).toBeNull();
  });

  it('says when the leaderboards cannot be loaded', () => {
    expectBoards().flush('', { status: 500, statusText: 'down' });
    fixture.detectChanges();
    expect(el().textContent).toContain("couldn't be loaded");
  });

  const standing = (userID: number, gamertag: string, extra: Partial<PlayerAllTimeRankDto> = {}): PlayerAllTimeRankDto => ({
    userID,
    gamertag,
    matchedAlias: null,
    pastGamertags: [],
    isDummyUser: false,
    rings: { rank: 1, totalRanked: 40, statValue: 5, secondaryText: '5 Titles' },
    goals: { rank: 2, totalRanked: 300, statValue: 120, secondaryText: '4 / G in Halo 3' },
    kills: { rank: 10, totalRanked: 250, statValue: 350, secondaryText: '1.75 K/D' },
    gamesPlayed: { rank: 15, totalRanked: 250, statValue: 30, secondaryText: '3 Seasons' },
    carrierStops: { rank: null, totalRanked: 200, statValue: 0, secondaryText: null },
    ...extra,
  });
  const search = () => fixture.debugElement.query(By.directive(PlayerSearchComponent)).componentInstance as PlayerSearchComponent;
  const ranked = (match: { query?: string, userId?: string, formats?: string[] }) => http.expectOne(r => r.url === '/api/leaderboards/player-rank'
    && r.params.get('query') === (match.query ?? null) && r.params.get('userID') === (match.userId ?? null) && asks(match.formats ?? null)(r));
  const showBoards = () => {
    expectBoards().flush(boards);
    fixture.detectChanges();
  };
  const message = () => el().querySelector('.hud-empty')?.textContent!.trim();

  it('shows the standing of a player, highlights them across cards, and pins their rank on cards where they are outside Top 50', () => {
    showBoards();
    search().pick({ userID: 1, name: 'Legendary', pastGamertag: null, matchedName: null, kind: null, years: null });
    fixture.detectChanges();
    expect(el().querySelector('app-skeleton')!.textContent!.trim()).toBe('Loading all-time records…');

    ranked({ query: 'Legendary', userId: '1' }).flush(standing(1, 'Legendary'));
    fixture.detectChanges();
    expect(el().querySelector('app-player-spotlight a')!.textContent!.trim()).toBe('Legendary');
    expect(el().querySelector('.hud-empty')).toBeNull();
    // Highlighted in Rings and Goals cards, pinned at bottom of Kills/Games/Stops where userID 1 isn't in the list
    expect(card('rings').querySelector('.board__row--highlighted')!.textContent).toContain('Legendary');
    expect(card('goals').querySelector('.board__row--highlighted')!.textContent).toContain('Legendary');
    expect(card('kills').querySelector('.alltime-card__pinned')!.textContent).toContain('10');
    expect(card('kills').querySelector('.alltime-card__head')!.textContent).toContain('#10 of 250');
    expect(card('stops').querySelector('.alltime-card__head')!.textContent).toContain('Unranked');
    expect(card('stops').querySelector('.alltime-card__pinned .alltime-row__sub')).toBeNull();
    expect(el().querySelector<HTMLInputElement>('#playerSearchInput')!.value).toBe('Legendary');

    // A spotlight tile focuses its card
    el().querySelectorAll<HTMLButtonElement>('app-player-spotlight .hud-grid button')[1].click();
    fixture.detectChanges();
    expect(fixture.componentInstance.board()).toBe('goals');
    expect(card('goals').classList).toContain('alltime-card--focused');

    // Closing it empties the search and drops the highlight
    el().querySelector<HTMLButtonElement>('[aria-label="Clear player standing"]')!.click();
    fixture.detectChanges();
    expect(el().querySelector('app-player-spotlight')).toBeNull();
    expect(el().querySelector('.board__row--highlighted')).toBeNull();
    expect(el().querySelector<HTMLInputElement>('#playerSearchInput')!.value).toBe('');
  });

  it('looks up the text searched, and says when no player matches', () => {
    showBoards();
    search().query.set('Silva');
    search().submit();
    ranked({ query: 'Silva' }).flush({ status: 404, title: 'Not found' }, { status: 404, statusText: 'Not Found' });
    fixture.detectChanges();
    expect(message()).toBe('No player found matching "Silva".');
    expect(el().querySelector('app-player-spotlight')).toBeNull();
  });

  it('says when the standing cannot be loaded', () => {
    showBoards();
    search().query.set('Silva');
    search().submit();
    ranked({ query: 'Silva' }).flush('', { status: 500, statusText: 'down' });
    fixture.detectChanges();
    expect(message()).toBe('Failed to load ranking for "Silva".');
    expect(el().querySelector('.hud-empty--error')!.getAttribute('role')).toBe('alert');
  });

  it('cancels an older lookup, so a late answer never replaces the newer player', () => {
    showBoards();
    search().pick({ userID: 1, name: 'Legendary', pastGamertag: null, matchedName: null, kind: null, years: null });
    const older = ranked({ query: 'Legendary', userId: '1' });
    search().pick({ userID: 2, name: 'Killer', pastGamertag: null, matchedName: null, kind: null, years: null });
    expect(older.cancelled).toBeTrue();
    ranked({ query: 'Killer', userId: '2' }).flush(standing(2, 'Killer'));
    fixture.detectChanges();
    expect(fixture.componentInstance.spotlight()!.userID).toBe(2);
  });

  it('clearing the search drops the standing and the lookup in flight', () => {
    showBoards();
    search().pick({ userID: 1, name: 'Legendary', pastGamertag: null, matchedName: null, kind: null, years: null });
    ranked({ query: 'Legendary', userId: '1' }).flush(standing(1, 'Legendary'));
    search().pick({ userID: 2, name: 'Killer', pastGamertag: null, matchedName: null, kind: null, years: null });
    const pending = ranked({ query: 'Killer', userId: '2' });
    search().clear();
    fixture.detectChanges();
    expect(pending.cancelled).toBeTrue();
    expect(el().querySelector('app-player-spotlight')).toBeNull();
    expect(el().querySelector('.hud-empty')).toBeNull();
  });

  const chooseFormats = (...formats: LeaderboardFilter[]) => {
    fixture.componentInstance.setFormats(formats);
    expectBoards(formats.length === 3 ? null : formats).flush(boards);
  };

  it('looks the standing up again for the formats chosen, and not with none shown', () => {
    showBoards();
    chooseFormats('Tournament');
    http.expectNone('/api/leaderboards/player-rank');

    search().pick({ userID: 1, name: 'Legendary', pastGamertag: null, matchedName: null, kind: null, years: null });
    ranked({ query: 'Legendary', userId: '1', formats: ['Tournament'] }).flush(standing(1, 'Legendary'));
    chooseFormats('LeagueSeason', 'Tournament', 'LateLeague');
    ranked({ query: 'Legendary', userId: '1' }).flush(standing(1, 'Legendary', { rings: { rank: 3, totalRanked: 90, statValue: 6, secondaryText: null } }));
    fixture.detectChanges();
    expect(el().querySelector('app-player-spotlight .hud-grid button')!.textContent).toContain('#3');
  });

  it('looks up the player last asked for on a new format, not the one still shown', () => {
    showBoards();
    search().pick({ userID: 1, name: 'Legendary', pastGamertag: null, matchedName: null, kind: null, years: null });
    ranked({ query: 'Legendary', userId: '1' }).flush(standing(1, 'Legendary'));
    search().pick({ userID: 2, name: 'Killer', pastGamertag: null, matchedName: null, kind: null, years: null });
    const pending = ranked({ query: 'Killer', userId: '2' });

    chooseFormats('Tournament');
    expect(pending.cancelled).toBeTrue();
    ranked({ query: 'Killer', userId: '2', formats: ['Tournament'] }).flush(standing(2, 'Killer'));
    fixture.detectChanges();
    expect(fixture.componentInstance.spotlight()!.userID).toBe(2);
  });

  it('looks the first player up again for a new format chosen while their standing loads', () => {
    showBoards();
    search().query.set('Silva');
    search().submit();
    const pending = ranked({ query: 'Silva' });

    chooseFormats('Tournament');
    expect(pending.cancelled).toBeTrue();
    ranked({ query: 'Silva', formats: ['Tournament'] }).flush(standing(5, 'Silva'));
    fixture.detectChanges();
    expect(fixture.componentInstance.spotlight()!.userID).toBe(5);
  });

  it('looks nobody up on a new format once the standing is closed', () => {
    showBoards();
    search().pick({ userID: 1, name: 'Legendary', pastGamertag: null, matchedName: null, kind: null, years: null });
    ranked({ query: 'Legendary', userId: '1' }).flush(standing(1, 'Legendary'));
    fixture.componentInstance.clearSpotlight();
    chooseFormats('Tournament');
    expect(http.match(r => r.url === '/api/leaderboards/player-rank')).withContext('rank lookups').toEqual([]);
  });

  it('closing the standing drops the suggestions the box was still searching for', () => {
    jasmine.clock().install();
    try {
      showBoards();
      search().pick({ userID: 1, name: 'Legendary', pastGamertag: null, matchedName: null, kind: null, years: null });
      ranked({ query: 'Legendary', userId: '1' }).flush(standing(1, 'Legendary'));
      fixture.detectChanges();
      const input = el().querySelector<HTMLInputElement>('#playerSearchInput')!;
      input.value = 'ab';
      input.dispatchEvent(new Event('input'));
      fixture.detectChanges();

      el().querySelector<HTMLButtonElement>('[aria-label="Clear player standing"]')!.click();
      fixture.detectChanges();
      jasmine.clock().tick(SEARCH_DEBOUNCE_MS * 2);
      http.expectNone(r => r.url === '/api/leaderboards/players');
      expect(input.value).toBe('');
      expect(search().open()).toBeFalse();
      expect(el().querySelector('app-player-spotlight')).toBeNull();
    } finally {
      jasmine.clock().uninstall();
    }
  });

  it('pins an unranked rings spotlight below the rings card and shows empty messages when filtered lists are empty', () => {
    expectBoards().flush({
      ringLeaders: [],
      dynasties: [],
      goalLeaders: [],
      killLeaders: [],
      gamesPlayedLeaders: [],
      carrierStopLeaders: [],
    });
    fixture.detectChanges();

    expect(card('rings').textContent).toContain('No leaders for this filter.');
    expect(card('dynasties').textContent).toContain('No leaders for this filter.');
    expect(card('goals').textContent).toContain('No leaders for this filter.');

    search().pick({ userID: 99, name: 'Rookie', pastGamertag: null, matchedName: null, kind: null, years: null });
    ranked({ query: 'Rookie', userId: '99' }).flush(standing(99, 'Rookie', {
      rings: { rank: null, totalRanked: 40, statValue: 0, secondaryText: null },
    }));
    fixture.detectChanges();

    expect(card('rings').querySelector('.alltime-card__head')!.textContent).toContain('Unranked');
    const pinnedRank = card('rings').querySelector('.alltime-card__pinned .alltime-row__rank')!;
    expect(pinnedRank.textContent!.trim()).toBe('-');
    expect(pinnedRank.getAttribute('aria-label')).toBe('Unranked');
  });
});
