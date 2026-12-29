import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import { provideRouter } from '@angular/router';
import { SiteCardKind } from '../richText';
import { RichTextCardComponent } from './richTextCard.component';

describe('RichTextCardComponent', () => {
  let fixture: ComponentFixture<RichTextCardComponent>;
  let http: HttpTestingController;
  const element = () => fixture.nativeElement as HTMLElement;
  const link = () => element().querySelector('a')!;

  function show(kind: SiteCardKind, id: number): void {
    TestBed.configureTestingModule({ providers: [provideHttpClient(), provideHttpClientTesting(), provideRouter([])] });
    fixture = TestBed.createComponent(RichTextCardComponent);
    fixture.componentRef.setInput('kind', kind);
    fixture.componentRef.setInput('id', id);
    http = TestBed.inject(HttpTestingController);
    fixture.detectChanges();
  }

  afterEach(() => http.verify());

  it('names a season, linking to it', async () => {
    show('season', 12);
    expect(element().textContent).toContain('Season #12');
    expect(link().getAttribute('href')).toBe('/season/12');

    http.expectOne('/api/seasons/12/name').flush('Autumn Brawl');
    await fixture.whenStable();

    expect(element().textContent).toContain('Autumn Brawl');
    expect(link().getAttribute('href')).toBe('/season/12');
  });

  it("names a team with its season, linking to the team's page there", async () => {
    show('team', 5);
    expect(link().getAttribute('href')).toBe('/history/team/5');

    http.expectOne('/api/teams/5').flush({ teamName: 'Hammer Bros', season: { seasonID: 12, leagueName: 'Open', seasonName: 'Autumn Brawl' } });
    await fixture.whenStable();

    expect(element().textContent).toContain('Hammer Bros');
    expect(element().textContent).toContain('Open Autumn Brawl');
    expect(link().getAttribute('href')).toBe('/season/12/team/5');
  });

  it('names a player by gamertag, else display name, else number', async () => {
    show('player', 7);
    expect(link().getAttribute('href')).toBe('/profile/7');
    http.expectOne('/api/users/7/stats').flush({ gamertag: null, displayName: 'Sarge' });
    await fixture.whenStable();

    expect(element().textContent).toContain('Sarge');
  });

  it("names a match by its teams", async () => {
    show('match', 31);
    expect(link().getAttribute('href')).toBe('/seasonmatch/31');
    http.expectOne(request => request.url.startsWith('/api/season-matches/31')).flush({ homeTeamName: 'Red', awayTeamName: null });
    await fixture.whenStable();

    expect(element().textContent).toContain('Red vs TBD');
  });

  it('keeps the number when the page cannot be read', async () => {
    show('season', 12);

    http.expectOne('/api/seasons/12/name').flush(null, { status: 404, statusText: 'Not Found' });
    await fixture.whenStable();

    expect(element().textContent).toContain('Season #12');
  });

  it('prefers a player\'s gamertag, and names a match with an open side', async () => {
    show('player', 7);
    http.expectOne('/api/users/7/stats').flush({ gamertag: 'Sarge Prime', displayName: 'Sarge' });
    await fixture.whenStable();
    expect(element().textContent).toContain('Sarge Prime');
  });

  it('names a match with no home team yet', async () => {
    show('match', 31);
    http.expectOne(request => request.url.startsWith('/api/season-matches/31')).flush({ homeTeamName: null, awayTeamName: 'Blue' });
    await fixture.whenStable();
    expect(element().textContent).toContain('TBD vs Blue');
  });

  it("names a team an imported season's match lacks as unknown", async () => {
    show('match', 31);
    http.expectOne(request => request.url.startsWith('/api/season-matches/31')).flush({ homeTeamName: 'Red', awayTeamName: null, isImported: true });
    await fixture.whenStable();
    expect(element().textContent).toContain('Red vs Unknown team');
  });

  it('names a BYE on the away side', async () => {
    show('match', 31);
    http.expectOne(request => request.url.startsWith('/api/season-matches/31')).flush({ homeTeamName: 'Red', awayTeamName: null, awayTeamResult: 'Bye' });
    await fixture.whenStable();
    expect(element().textContent).toContain('Red vs BYE');
  });

  it('names a BYE on the home side', async () => {
    show('match', 32);
    http.expectOne(request => request.url.startsWith('/api/season-matches/32')).flush({ homeTeamName: null, homeTeamResult: 'Bye', awayTeamName: 'Blue' });
    await fixture.whenStable();
    expect(element().textContent).toContain('BYE vs Blue');
  });

  it('names a player with neither a gamertag nor a display name by number', async () => {
    show('player', 7);
    http.expectOne('/api/users/7/stats').flush({ gamertag: null, displayName: null });
    await fixture.whenStable();
    expect(element().textContent).toContain('Player 7');
  });
});
