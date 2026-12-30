import { ComponentFixture, TestBed } from '@angular/core/testing';
import { provideHttpClient, withXhr } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { provideRouter } from '@angular/router';
import { SeasonsComponent } from './seasons.component';
import type { SeasonListItemDto } from '@api/models';
import { seasonInfo } from '@shared/testing/seasonInfo.stub';
import { chooseOption, optionLabels, selectedText } from '@shared/testing/matSelect';

function season(seasonID: number, changes: Partial<SeasonListItemDto> = {}): SeasonListItemDto {
  return { ...seasonInfo(seasonID), teamCount: 4, playerCount: 20, champions: [], teamNames: [], ...changes };
}

describe('SeasonsComponent', () => {
  let fixture: ComponentFixture<SeasonsComponent>;
  let http: HttpTestingController;
  const all = [
    season(12, { seasonName: 'Autumn Brawl', hasEnded: false }),
    season(5, { seasonName: 'Summer League 2010', year: 2010, start: '2010-06-01T00:00:00Z', gameVersionID: 1, gameVersionName: 'Halo 3', isHistorical: true,
      historicalSourceUrl: 'https://docs.google.com/spreadsheets/d/x',
      champions: [{ tier: 'Pro', teamID: 41, teamName: 'Relentless', roster: [] }], teamNames: ['Bomb Squad', 'Relentless'] }),
    season(7, { seasonName: 'Respawn Fall Series', leagueID: 2, leagueName: 'GWL', gameVersionID: null, gameVersionName: null, format: 'Tournament' }),
  ];

  beforeEach(() => {
    TestBed.configureTestingModule({ providers: [provideHttpClient(withXhr()), provideHttpClientTesting(), provideRouter([])] });
    http = TestBed.inject(HttpTestingController);
    fixture = TestBed.createComponent(SeasonsComponent);
    fixture.detectChanges();
    http.expectOne('/api/seasons/current').flush(12);
    http.expectOne('/api/seasons/12/rules').flush({ seasonID: 12, isPublished: true, content: '{"type":"doc"}', publishedAt: null });
    http.expectOne(r => r.url === '/api/seasons' && r.params.get('pageSize') === '250' && !r.params.has('leagueID'))
      .flush({ totalCount: all.length, results: all });
    fixture.detectChanges();
  });

  afterEach(() => http.verify());

  const el = () => fixture.nativeElement as HTMLElement;
  const names = () => Array.from(el().querySelectorAll('.season-card__name')).map(a => a.textContent!.trim());
  /** The filters, in order: league, game, format, year. */
  const selects = () => Array.from(el().querySelectorAll('mat-select'));

  it("links the current season's rules once it has published some, by the season running now", () => {
    const link = el().querySelector<HTMLAnchorElement>('a.seasons-rules-link')!;

    expect(link.textContent).toContain('current season');
    expect(link.getAttribute('href')).toBe('/season/12/rules');
  });

  it('lists every season, linked, with its current badge, champions and spreadsheet', () => {
    expect(names()).toEqual(['Autumn Brawl', 'Summer League 2010', 'Respawn Fall Series']);
    const cards = el().querySelectorAll('.season-card');
    expect(cards[0].textContent).toContain('Current');
    expect(Array.from(cards[1].querySelectorAll('a')).map(a => a.getAttribute('href')))
      .toEqual(['/season/5', '/seasons?year=2010', '/seasons?league=1', '/seasons?game=1', '/season/5/team/41', 'https://docs.google.com/spreadsheets/d/x']);
  });

  it('offers the leagues and games there are seasons of', () => {
    const [leagues, games] = selects();
    expect(optionLabels(fixture, leagues)).toEqual(['All leagues', 'AGLA', 'GWL']);
    expect(optionLabels(fixture, games)).toEqual(['All games', 'Halo 3', 'Halo Infinite']);
  });

  it('shows every filter at All until one is chosen', async () => {
    const shown: string[] = [];
    for (const select of selects())
      shown.push(await selectedText(fixture, select));
    expect(shown).toEqual(['All leagues', 'All games', 'All formats', 'All years']);
  });

  it('asks for the seasons of the chosen league and game, and all again', () => {
    const [league, game] = selects();
    chooseOption(fixture, league, 'GWL');
    http.expectOne(r => r.params.get('leagueID') === '2' && !r.params.has('gameVersionID')).flush({ totalCount: 1, results: [all[2]] });
    chooseOption(fixture, game, 'Halo Infinite');
    http.expectOne(r => r.params.get('leagueID') === '2' && r.params.get('gameVersionID') === '6').flush({ totalCount: 0, results: [] });
    fixture.detectChanges();
    expect(names()).toEqual([]);
    expect(el().textContent).toContain('No seasons match.');
    expect(optionLabels(fixture, league)).withContext('The options stay those of every season').toHaveSize(3);

    chooseOption(fixture, league, 'All leagues');
    http.expectOne(r => !r.params.has('leagueID') && r.params.get('gameVersionID') === '6').flush({ totalCount: 1, results: [all[0]] });
    fixture.detectChanges();
    expect(fixture.componentInstance.selectedLeague()).toBeNull();
    expect(names()).toEqual(['Autumn Brawl']);
  });

  it('labels a tournament, not a league season', () => {
    const labels = Array.from(el().querySelectorAll('.season-card')).map(c => c.querySelector('.season-card__format')?.textContent!.trim() ?? null);
    expect(labels).toEqual([null, null, 'Tournament']);
  });

  it('asks for the seasons of the chosen format, and every format again', () => {
    const format = selects()[2];
    expect(optionLabels(fixture, format)).toEqual(['All formats', 'League season', 'Tournament']);
    chooseOption(fixture, format, 'Tournament');
    http.expectOne(r => r.params.get('format') === 'Tournament').flush({ totalCount: 0, results: [] });
    chooseOption(fixture, format, 'All formats');
    http.expectOne(r => !r.params.has('format')).flush({ totalCount: all.length, results: all });
    fixture.detectChanges();
    expect(names()).toHaveSize(3);
  });

  it('charts the players a year of the seasons shown, from two years', () => {
    const chart = () => (fixture.nativeElement as HTMLElement).querySelector('section[aria-labelledby="seasons-history"] app-chart');
    expect(chart()!.getAttribute('aria-label')).toMatch(/^Players a year across .*: 2010 20, 2011 0, .* 2025 \d+$/);
    fixture.componentInstance.query.set('Autumn');
    fixture.detectChanges();
    expect(chart()).toBeNull();
  });

  it('searches by season name or champion team', () => {
    const input = el().querySelector('input')!;
    input.value = 'relent';
    input.dispatchEvent(new Event('input'));
    fixture.detectChanges();
    expect(names()).toEqual(['Summer League 2010']);
  });

  it('searches by the name of any team that played the season', () => {
    const input = el().querySelector('input')!;
    input.value = 'BOMB';
    input.dispatchEvent(new Event('input'));
    fixture.detectChanges();
    expect(names()).toEqual(['Summer League 2010']);
    input.value = 'nobody';
    input.dispatchEvent(new Event('input'));
    fixture.detectChanges();
    expect(names()).toEqual([]);
  });

  it('offers the years there are seasons of, latest first, and asks for the chosen year\'s seasons', () => {
    const year = selects()[3];
    expect(optionLabels(fixture, year)).toEqual(['All years', '2025', '2010']);
    chooseOption(fixture, year, '2010');
    http.expectOne(r => r.params.get('year') === '2010' && !r.params.has('leagueID')).flush({ totalCount: 1, results: [all[1]] });
    fixture.detectChanges();
    expect(names()).toEqual(['Summer League 2010']);
    expect(fixture.componentInstance.selectedYear()).toBe(2010);

    chooseOption(fixture, year, 'All years');
    http.expectOne(r => r.url === '/api/seasons' && !r.params.has('year')).flush({ totalCount: all.length, results: all });
    fixture.detectChanges();
    expect(names()).toHaveSize(3);
  });

  it('loads a year chosen here once, and again when a link opens another year', () => {
    chooseOption(fixture, selects()[3], '2010');
    http.expectOne(r => r.params.get('year') === '2010').flush({ totalCount: 1, results: [all[1]] });
    fixture.componentRef.setInput('year', '2010');
    fixture.detectChanges();
    http.expectNone(r => r.url === '/api/seasons');

    fixture.componentRef.setInput('year', '2025');
    fixture.detectChanges();
    http.expectOne(r => r.params.get('year') === '2025').flush({ totalCount: 2, results: [all[0], all[2]] });
    fixture.detectChanges();
    expect(names()).toEqual(['Autumn Brawl', 'Respawn Fall Series']);
  });

  it('shows only the latest filters\' list: an older answer is dropped', () => {
    const [league, game] = selects();
    chooseOption(fixture, league, 'GWL');
    const older = http.expectOne(r => r.params.get('leagueID') === '2' && !r.params.has('gameVersionID'));
    chooseOption(fixture, game, 'Halo 3');
    expect(older.cancelled).toBeTrue();
    http.expectOne(r => r.params.get('leagueID') === '2' && r.params.get('gameVersionID') === '1').flush({ totalCount: 1, results: [all[1]] });
    fixture.detectChanges();
    expect(names()).toEqual(['Summer League 2010']);
  });

  it('labels every filter control', () => {
    expect(Array.from(el().querySelectorAll('mat-select, input'), control => control.closest('mat-form-field')!.querySelector('mat-label')!.textContent!.trim()))
      .toEqual(['League', 'Game', 'Format', 'Year', 'Search']);
    expect(el().querySelector('app-skeleton')).toBeNull();
  });
});

describe('SeasonsComponent failing', () => {
  it('shows a skeleton in place of the list until the first one is in', () => {
    TestBed.configureTestingModule({ providers: [provideHttpClient(withXhr()), provideHttpClientTesting(), provideRouter([])] });
    const http = TestBed.inject(HttpTestingController);
    const fixture = TestBed.createComponent(SeasonsComponent);
    fixture.detectChanges();
    const skeleton = () => (fixture.nativeElement as HTMLElement).querySelector('app-skeleton');
    expect(skeleton()).not.toBeNull();
    expect((fixture.nativeElement as HTMLElement).textContent).not.toContain('No seasons match.');
    http.expectOne(r => r.url === '/api/seasons').flush({ totalCount: 0, results: [] });
    fixture.detectChanges();
    expect(skeleton()).toBeNull();
  });

  it('shows the page, empty, when the list cannot be loaded', () => {
    TestBed.configureTestingModule({ providers: [provideHttpClient(withXhr()), provideHttpClientTesting(), provideRouter([])] });
    const http = TestBed.inject(HttpTestingController);
    const fixture = TestBed.createComponent(SeasonsComponent);
    fixture.detectChanges();
    http.expectOne(r => r.url === '/api/seasons').flush('', { status: 500, statusText: 'down' });
    fixture.detectChanges();
    expect(fixture.componentInstance.loaded()).toBeTrue();
    expect((fixture.nativeElement as HTMLElement).textContent).toContain('No seasons match.');
  });
});

describe('SeasonsComponent opened from a league or game label', () => {
  it('lists the seasons of the filters in the URL, with every league and game still to choose from', async () => {
    TestBed.configureTestingModule({ providers: [provideHttpClient(withXhr()), provideHttpClientTesting(), provideRouter([])] });
    const http = TestBed.inject(HttpTestingController);
    const fixture = TestBed.createComponent(SeasonsComponent);
    fixture.componentRef.setInput('league', '2');
    fixture.componentRef.setInput('format', 'Tournament');
    fixture.detectChanges();

    http.expectOne('/api/seasons/current').flush(0);
    http.expectOne(r => r.url === '/api/seasons' && !r.params.has('leagueID') && !r.params.has('format'))
      .flush({ totalCount: 2, results: [season(12), season(7, { leagueID: 2, leagueName: 'GWL' })] });
    http.expectOne(r => r.params.get('leagueID') === '2' && r.params.get('format') === 'Tournament')
      .flush({ totalCount: 1, results: [season(7, { seasonName: 'Respawn Fall Series', leagueID: 2, leagueName: 'GWL' })] });
    fixture.detectChanges();

    const el = fixture.nativeElement as HTMLElement;
    const [league, , format] = Array.from(el.querySelectorAll('mat-select'));
    expect(Array.from(el.querySelectorAll('.season-card__name')).map(a => a.textContent!.trim())).toEqual(['Respawn Fall Series']);
    expect(await selectedText(fixture, league)).toBe('GWL');
    expect(await selectedText(fixture, format)).toBe('Tournament');
    expect(optionLabels(fixture, league)).toHaveSize(3);
    http.verify();
  });

  it('lists the seasons of the year in the URL, with every year still to choose from', async () => {
    TestBed.configureTestingModule({ providers: [provideHttpClient(withXhr()), provideHttpClientTesting(), provideRouter([])] });
    const http = TestBed.inject(HttpTestingController);
    const fixture = TestBed.createComponent(SeasonsComponent);
    fixture.componentRef.setInput('year', '2010');
    fixture.detectChanges();

    http.expectOne('/api/seasons/current').flush(0);
    http.expectOne(r => r.url === '/api/seasons' && !r.params.has('year'))
      .flush({ totalCount: 2, results: [season(12), season(5, { seasonName: 'Summer League 2010', year: 2010 })] });
    http.expectOne(r => r.params.get('year') === '2010')
      .flush({ totalCount: 1, results: [season(5, { seasonName: 'Summer League 2010', year: 2010 })] });
    fixture.detectChanges();

    const el = fixture.nativeElement as HTMLElement;
    const year = el.querySelectorAll('mat-select')[3];
    expect(Array.from(el.querySelectorAll('.season-card__name')).map(a => a.textContent!.trim())).toEqual(['Summer League 2010']);
    expect(await selectedText(fixture, year)).toBe('2010');
    expect(optionLabels(fixture, year)).toEqual(['All years', '2025', '2010']);
    http.verify();
  });
});
