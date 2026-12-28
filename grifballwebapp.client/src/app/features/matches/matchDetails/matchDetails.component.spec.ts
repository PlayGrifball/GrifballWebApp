import { ComponentFixture, DeferBlockState, TestBed } from '@angular/core/testing';
import { provideHttpClient, withXhr } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { provideRouter } from '@angular/router';
import { describeMatch, MatchDetailsComponent, teamName } from './matchDetails.component';
import { formatSeconds, fromApiTimeSpan, MatchDetailsTeamDto, parseMatchDetails } from './matchDetailsDto';
import type { MatchDetailsDto as ApiMatchDetailsDto, MatchDetailsPlayerDto as ApiMatchDetailsPlayerDto } from '@api/models';
import { stubSourceButton } from '@shared/testing/stubSourceButton';
import { signal } from '@angular/core';
import { AccountService } from '@core/auth/account.service';

const MATCH_ID = '0f8fad5b-d9cb-469f-a165-70867728950e';
const URL = '/api/matches/' + MATCH_ID;

/** A player line as the API sends it. */
const player = (gamertag: string, overrides: Record<string, unknown> = {}) => ({
  userID: 7, xboxUserID: 2535400000000007, gamertag, goals: 3, personalScore: 1200, rank: 1, kills: 12, deaths: 5, assists: 4, kda: 8.333, suicides: 1,
  betrayals: 0, meleeKills: 9, powerWeaponKills: 2, maxKillingSpree: 4, calloutAssists: 1, shotsFired: 30, shotsHit: 15,
  accuracy: 50, damageDealt: 2000, damageTaken: 1500, averageLife: '00:00:45.5000000', timePlayed: '00:10:00', spawns: 6,
  objectivesCompleted: 0, joinedInProgress: false, leftInProgress: false,
  medals: [{ medalID: 1, name: 'Grand Slam', description: 'Score a goal', type: 'Mode', difficulty: 'Normal', count: 2 }],
  ...overrides,
}) as unknown as ApiMatchDetailsPlayerDto;

/** The match as the API sends it. */
const apiMatch = (overrides: Record<string, unknown> = {}) => ({
  matchID: MATCH_ID,
  startTime: '2026-10-30T23:05:00Z',
  endTime: '2026-10-30T23:15:00Z',
  duration: '00:10:00',
  seasonMatch: { seasonMatchID: 31, seasonID: 12, seasonName: 'Autumn Brawl', gameNumber: 2, bestOf: 3 },
  teams: [
    { teamID: 0, seasonTeamID: 1, seasonTeamName: 'Red Rampage', score: 5, outcome: 'Won', players: [player('Plasma Pete'), player('Ringer', { userID: null, joinedInProgress: true, leftInProgress: true, medals: [] })] },
    { teamID: 1, seasonTeamID: null, seasonTeamName: null, score: 3, outcome: 'DidNotFinish', players: [] },
  ],
  medals: [{ medalID: 1, name: 'Grand Slam', description: 'Score a goal', type: 'Mode', difficulty: 'Normal', count: 2 }],
  ...overrides,
}) as unknown as ApiMatchDetailsDto;

describe('matchDetailsDto', () => {
  it('reads a TimeSpan as seconds', () => {
    expect(fromApiTimeSpan('00:10:00')).toBe(600);
    expect(fromApiTimeSpan('00:00:41.5000000')).toBe(41.5);
    expect(fromApiTimeSpan('1.02:03:04')).toBe(93784);
    expect(fromApiTimeSpan('-00:00:05')).toBe(-5);
    expect(fromApiTimeSpan('nonsense')).toBe(0);
    expect(fromApiTimeSpan(null)).toBe(0);
  });

  it('formats seconds as m:ss, and h:mm:ss from an hour', () => {
    expect(formatSeconds(41.5)).toBe('0:42');
    expect(formatSeconds(600)).toBe('10:00');
    expect(formatSeconds(3725)).toBe('1:02:05');
    expect(formatSeconds(-3)).toBe('0:00');
  });

  it('parses the dates and durations, and keeps null', () => {
    const parsed = parseMatchDetails(apiMatch())!;
    expect(parsed.startTime?.toUTC().toISO()).toBe('2026-10-30T23:05:00.000Z');
    expect(parsed.duration).toBe(600);
    expect(parsed.teams[0].players[0].averageLife).toBe(45.5);
    expect(parsed.teams[0].players[0].timePlayed).toBe(600);
    expect(parseMatchDetails(null)).toBeNull();
  });

  it('tolerates missing lists', () => {
    const parsed = parseMatchDetails({ ...apiMatch(), startTime: null, teams: [{ teamID: 0 }], medals: undefined } as unknown as ApiMatchDetailsDto)!;
    expect(parsed.startTime).toBeNull();
    expect(parsed.teams[0].players).toEqual([]);
    expect(parsed.medals).toEqual([]);
    expect(parseMatchDetails({ ...apiMatch(), teams: undefined } as unknown as ApiMatchDetailsDto)!.teams).toEqual([]);
  });

  it('describes the match for search results and link previews', () => {
    expect(describeMatch(parseMatchDetails(apiMatch())!)).toEqual({
      title: 'Red Rampage 5–3 Team 2',
      description: 'Autumn Brawl, game 2 of best of 3: Red Rampage beat Team 2 5–3 on Oct 30, 2026. Every player\'s goals, kills, deaths and medals.',
    });
    // The winner first in the sentence, the teams in their order in the title
    const lost = parseMatchDetails(apiMatch({ seasonMatch: null, startTime: null, teams: [
      { teamID: 0, seasonTeamName: 'Sarge\'s Squad', score: 3, outcome: 'Lost' },
      { teamID: 1, seasonTeamName: 'Skill Diff', score: 5, outcome: 'Won' },
    ] }))!;
    expect(describeMatch(lost)).toEqual({
      title: 'Sarge\'s Squad 3–5 Skill Diff',
      description: 'Halo Infinite Grifball match: Skill Diff beat Sarge\'s Squad 5–3. Every player\'s goals, kills, deaths and medals.',
    });
    const tie = parseMatchDetails(apiMatch({ seasonMatch: null, startTime: null, teams: [
      { teamID: 0, seasonTeamName: null, score: 2, outcome: 'Tie' }, { teamID: 1, seasonTeamName: null, score: 2, outcome: 'Tie' },
    ] }))!;
    expect(describeMatch(tie).description).toBe('Halo Infinite Grifball match: Team 1 2–2 Team 2. Every player\'s goals, kills, deaths and medals.');
    expect(describeMatch(parseMatchDetails(apiMatch({ teams: [] }))!)).toEqual({ title: 'Match Details' });
  });

  it('names a team after its season team, or Infinite\'s side', () => {
    expect(teamName({ teamID: 0, seasonTeamName: 'Red Rampage' } as MatchDetailsTeamDto)).toBe('Red Rampage');
    expect(teamName({ teamID: 1, seasonTeamName: null } as MatchDetailsTeamDto)).toBe('Team 2');
  });
});

describe('MatchDetailsComponent', () => {
  let fixture: ComponentFixture<MatchDetailsComponent>;
  let httpMock: HttpTestingController;
  let el: HTMLElement;

  const commissioner = signal(false);

  beforeEach(async () => {
    commissioner.set(false);
    stubSourceButton(MatchDetailsComponent);
    await TestBed.configureTestingModule({
      imports: [MatchDetailsComponent],
      providers: [provideHttpClient(withXhr()), provideHttpClientTesting(), provideRouter([]), { provide: AccountService, useValue: { isEventOrganizer: commissioner, isSysAdmin: signal(false) } }],
    }).compileComponents();

    fixture = TestBed.createComponent(MatchDetailsComponent);
    fixture.componentRef.setInput('matchID', MATCH_ID);
    httpMock = TestBed.inject(HttpTestingController);
    el = fixture.nativeElement;
    fixture.detectChanges();
  });

  afterEach(() => httpMock.verify());

  it('offers the staff alone a match with a replay as a Blender file', async () => {
    const replay = { format: 1, decodedAt: '2026-12-01T00:00:00Z', court: null, mapAssetID: null, mapVersionID: null, hasCourtModel: false, map: null };
    httpMock.expectOne(URL).flush(apiMatch({ replay }));
    await fixture.whenStable();
    fixture.detectChanges();
    expect(el.querySelector('app-match-blend')).toBeNull();

    commissioner.set(true);
    fixture.detectChanges();
    expect(el.querySelector('app-match-blend')).not.toBeNull();
    httpMock.expectOne(`${URL}/blend`).flush({ state: 'Idle', progress: null, progressMessage: null, ready: false, finishedAt: null, error: null });
  });

  it('says it is loading until the match arrives', () => {
    httpMock.expectOne(URL);
    expect(fixture.componentInstance.headToHead()).toBeNull();
    expect(fixture.componentInstance.state()).toBe('loading');
    expect(el.textContent).toContain('Loading the match');
  });

  it('shows the score, every player\'s stats and the medals', async () => {
    httpMock.expectOne(URL).flush(apiMatch());
    await fixture.whenStable();
    fixture.detectChanges();

    const text = el.textContent!;
    expect(fixture.componentInstance.state()).toBe('loaded');
    expect(text).toContain('Autumn Brawl · Game 2 of best of 3');
    expect(text).toContain('Red Rampage');
    expect(text).toContain('Team 2');
    expect(text).toContain('Did not finish');
    expect(text).toContain('Length 10:00');
    expect(text).toContain('Joined late');
    expect(text).toContain('Left early');
    expect(text).toContain('No players recorded for this team.');
    expect(text).toContain('8.3');
    expect(text).toContain('15 / 30');
    expect(text).toContain('0:46');

    const kicker = el.querySelector<HTMLAnchorElement>('.md-kicker')!;
    expect(kicker.getAttribute('href')).toBe('/seasonmatch/31');
    const links = Array.from(el.querySelectorAll<HTMLAnchorElement>('a')).map(a => a.getAttribute('href'));
    expect(links).toContain('/season/12/team/1');
    expect(links).toContain('/profile/7');

    // The ringer has no account: their Xbox account's page instead of a profile
    const rows = Array.from(el.querySelectorAll('tbody tr'));
    expect(rows[1].querySelector('a')!.getAttribute('href')).toBe('/xbox/2535400000000007');
    expect(rows[1].textContent).toContain('Ringer');

    expect(el.querySelectorAll('.md-medal')).toHaveSize(2); // the match's, and Plasma Pete's
    expect(el.querySelector('.md-player')!.textContent).toContain('Plasma Pete');
    expect(el.querySelector('.md-player')!.textContent).toContain('×2');
  });

  it('titles the page after the match once it is in', async () => {
    httpMock.expectOne(URL).flush(apiMatch());
    await fixture.whenStable();
    expect(document.title).toBe('Red Rampage 5–3 Team 2 · Play Grifball');
    expect(document.head.querySelector('meta[name="description"]')!.getAttribute('content')).toContain('Red Rampage beat Team 2 5–3');
  });

  it('shows – for goals and points a custom mode packed and no one could read (#217)', async () => {
    httpMock.expectOne(URL).flush(apiMatch({
      teams: [{ teamID: 0, seasonTeamID: 1, seasonTeamName: 'Red Rampage', score: 5, outcome: 'Won', players: [player('Packed', { goals: null, personalScore: null })] }],
    }));
    await fixture.whenStable();
    fixture.detectChanges();

    const cells = Array.from(el.querySelectorAll('tbody tr')[0].querySelectorAll('td.hud-num')).map(td => td.textContent!.trim());
    expect(cells[0]).toBe('–');
    expect(cells.filter(c => c === '–')).toHaveSize(2);
  });

  it('draws the two teams head to head, described in words', async () => {
    httpMock.expectOne(URL).flush(apiMatch());
    await fixture.whenStable();
    fixture.detectChanges();

    const chart = el.querySelector('section[aria-labelledby="md-head-to-head"] app-chart');
    expect(chart?.getAttribute('aria-label')).toBe('Head to head, Red Rampage against Team 2: Goals 6 to 0, Kills 24 to 0, Deaths 10 to 0, '
      + 'Assists 8 to 0, Damage /100 40 to 0, Melee kills 18 to 0, Medals 2 to 0');
  });

  it('gives the replay the address of its court\'s 3D model, once the map has one', async () => {
    httpMock.expectOne(URL).flush(apiMatch({ replay: { format: 1, decodedAt: '2026-10-30T23:40:00Z', court: null,
      mapAssetID: 'b529f70d-0989-4d74-b688-baf51ca20f60', mapVersionID: 'f991948d-cf1e-4288-8ae7-7f3e64c88b74', hasCourtModel: true } }));
    await fixture.whenStable();

    expect(fixture.componentInstance.courtModel()).toBe('/api/maps/b529f70d-0989-4d74-b688-baf51ca20f60/f991948d-cf1e-4288-8ae7-7f3e64c88b74/court-model');
  });

  it('names the map the match was played on, links its Waypoint page, and says when the version is not the latest', async () => {
    const map = { name: 'Grifball Court', description: 'A court', authorGamertag: 'Sgt Grif', isLatestVersion: false,
      waypointUrl: 'https://www.halowaypoint.com/halo-infinite/ugc/maps/b529f70d-0989-4d74-b688-baf51ca20f60',
      thumbnailUrl: 'https://blobs-infiniteugc.svc.halowaypoint.com/ugcstorage/map/b529f70d-0989-4d74-b688-baf51ca20f60/f991948d-cf1e-4288-8ae7-7f3e64c88b74/images/thumbnail.jpg' };
    httpMock.expectOne(URL).flush(apiMatch({ replay: { format: 1, decodedAt: '2026-10-30T23:40:00Z', court: null,
      mapAssetID: 'b529f70d-0989-4d74-b688-baf51ca20f60', mapVersionID: 'f991948d-cf1e-4288-8ae7-7f3e64c88b74', hasCourtModel: false, map } }));
    await fixture.whenStable();
    fixture.detectChanges();

    const line = el.querySelector('.md-map');
    const link = line?.querySelector('a');
    expect(link?.textContent).toBe('Grifball Court');
    expect(link?.getAttribute('href')).toBe(map.waypointUrl);
    expect(link?.getAttribute('rel')).toBe('noopener');
    expect(line?.textContent).toContain('by Sgt Grif');
    expect(line?.querySelector('.md-note')?.textContent).toBe('Older version');
  });

  it('names the game mode and links its Waypoint page, or says it is no longer published', async () => {
    const mode = { assetID: '6549a548-a83f-4b99-ae38-6c7ae04a1723', published: true, name: 'AGLA | Octane Grifball', description: 'Competitive',
      authorGamertag: 'Deathcrawller', isLatestVersion: false, waypointUrl: 'https://www.halowaypoint.com/halo-infinite/ugc/modes/6549a548-a83f-4b99-ae38-6c7ae04a1723' };
    httpMock.expectOne(URL).flush(apiMatch({ mode }));
    await fixture.whenStable();
    fixture.detectChanges();

    const line = el.querySelector('.md-mode');
    const link = line?.querySelector('a');
    expect(link?.textContent).toBe('AGLA | Octane Grifball');
    expect(link?.getAttribute('href')).toBe(mode.waypointUrl);
    expect(line?.textContent).toContain('by Deathcrawller');
    expect(line?.querySelector('.md-note')?.textContent).toBe('Older version');
  });

  it('says a game mode its author took down is no longer published, with no link', async () => {
    httpMock.expectOne(URL).flush(apiMatch({ mode: { assetID: '0ef3ec42-afa9-4fd5-87b5-aeb047298261', published: false, name: null, description: null, authorGamertag: null, isLatestVersion: null, waypointUrl: null } }));
    await fixture.whenStable();
    fixture.detectChanges();

    const line = el.querySelector('.md-mode');
    expect(line?.querySelector('a')).toBeNull();
    expect(line?.textContent).toContain('no longer published');
  });

  it('says no author it does not know, and no note on the map\'s latest version', async () => {
    httpMock.expectOne(URL).flush(apiMatch({ replay: { format: 1, decodedAt: '2026-10-30T23:40:00Z', court: null, mapAssetID: null, mapVersionID: null, hasCourtModel: false,
      map: { name: 'Court', description: null, authorGamertag: null, isLatestVersion: true, waypointUrl: 'https://example.test/m', thumbnailUrl: 'https://example.test/t.jpg' } } }));
    await fixture.whenStable();
    fixture.detectChanges();

    const line = el.querySelector('.md-map');
    expect(line?.textContent).not.toContain('by ');
    expect(line?.querySelector('.md-note')).toBeNull();
  });

  it('offers the replay of a match that has one, under the sides\' names, and none otherwise', async () => {
    httpMock.expectOne(URL).flush(apiMatch({ replay: { format: 1, decodedAt: '2026-10-30T23:40:00Z', court: null, mapAssetID: null, mapVersionID: null, hasCourtModel: false } }));
    await fixture.whenStable();
    fixture.detectChanges();

    const section = el.querySelector('section[aria-labelledby="md-replay"]');
    expect(section?.querySelector('h2')?.textContent).toBe('Replay');
    expect(fixture.componentInstance.sideNames()).toEqual(['Red Rampage', 'Team 2']);
    // The players with an account (the ringer has none): whose Spartans the 3D view can show
    expect(fixture.componentInstance.replayUsers()).toEqual([{ xuid: '2535400000000007', userID: 7 }]);
    expect(fixture.componentInstance.courtModel()).toBeNull();
    expect(el.querySelector('.md-map')).toBeNull(); // no map named until Halo's map service was read
    // The viewer's code loads when the section is scrolled to: here, at once
    const [viewer] = await fixture.getDeferBlocks();
    await viewer.render(DeferBlockState.Complete);
    fixture.detectChanges();
    expect(section?.querySelector('app-match-replay')).not.toBeNull();
    httpMock.expectOne(r => decodeURIComponent(r.urlWithParams) === URL + '/replay?v=2026-10-30T23:40:00Z').flush(new Blob(), { status: 404, statusText: 'Not Found' });
  });

  it('offers no replay for a match without one', async () => {
    httpMock.expectOne(URL).flush(apiMatch());
    await fixture.whenStable();
    fixture.detectChanges();

    expect(el.querySelector('section[aria-labelledby="md-replay"]')).toBeNull();
    expect(parseMatchDetails(apiMatch())!.replay).toBeNull();
  });

  it('draws no head to head for a match without two teams', async () => {
    httpMock.expectOne(URL).flush(apiMatch({ teams: [{ teamID: 0, seasonTeamID: null, seasonTeamName: null, score: 5, outcome: 'Won', players: [player('Solo')] }] }));
    await fixture.whenStable();
    fixture.detectChanges();

    expect(el.querySelector('section[aria-labelledby="md-head-to-head"]')).toBeNull();
  });

  it('says when no medals were earned and the game was not reported', async () => {
    httpMock.expectOne(URL).flush(apiMatch({ seasonMatch: null, startTime: null, medals: [] }));
    await fixture.whenStable();
    fixture.detectChanges();

    expect(el.textContent).toContain('Halo Infinite match');
    expect(el.textContent).toContain('No medals were earned in this match.');
    expect(el.textContent).not.toContain('Played ');
    expect(el.querySelector('a[href^="/season/"]')).toBeNull();
  });

  it('says the match has not been pulled on a 404', async () => {
    httpMock.expectOne(URL).flush(null, { status: 404, statusText: 'Not Found' });
    await fixture.whenStable();
    fixture.detectChanges();

    expect(fixture.componentInstance.state()).toBe('notFound');
    expect(el.textContent).toContain('has not been pulled');
  });

  it('says the match has not been pulled when the API answers with nothing', async () => {
    httpMock.expectOne(URL).flush(null);
    await fixture.whenStable();

    expect(fixture.componentInstance.state()).toBe('notFound');
  });

  it('says the request failed on a server error', async () => {
    httpMock.expectOne(URL).flush('boom', { status: 500, statusText: 'Server Error' });
    await fixture.whenStable();
    fixture.detectChanges();

    expect(fixture.componentInstance.state()).toBe('error');
    expect(el.querySelector('[role="alert"]')!.textContent).toContain('Could not load the match');
  });

  it('loads again when the match ID changes', async () => {
    httpMock.expectOne(URL).flush(apiMatch());
    await fixture.whenStable();

    // Drawing the page starts the new request (whenStable would wait for it: the page is loading)
    fixture.componentRef.setInput('matchID', 'other');
    fixture.detectChanges();

    httpMock.expectOne('/api/matches/other');
    expect(fixture.componentInstance.state()).toBe('loading');
    expect(fixture.componentInstance.details()).toBeNull();
  });

  it('cancels the previous match\'s request when the match ID changes before it answers', async () => {
    const first = httpMock.expectOne(URL);

    fixture.componentRef.setInput('matchID', 'other');
    fixture.detectChanges();

    expect(first.cancelled).toBeTrue();
    httpMock.expectOne('/api/matches/other').flush(apiMatch({ matchID: 'other' }));
    await fixture.whenStable();

    expect(fixture.componentInstance.state()).toBe('loaded');
    expect(fixture.componentInstance.details()!.matchID).toBe('other');
  });

  it('cancels the request when the page is left', () => {
    const request = httpMock.expectOne(URL);

    fixture.destroy();

    expect(request.cancelled).toBeTrue();
  });
});
