import { ComponentFixture, TestBed } from '@angular/core/testing';
import { PLATFORM_ID } from '@angular/core';
import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { provideRouter } from '@angular/router';
import { LiveService } from '@core/live/live.service';
import type { LowPriorityPlayerDto, QuickSearchDto } from '@api/models';
import { LateLeagueLowPriorityComponent } from './lateLeagueLowPriority.component';
import { said } from './lateLeagueLowPriority.store';

describe('LateLeagueLowPriorityComponent', () => {
  let fixture: ComponentFixture<LateLeagueLowPriorityComponent>;
  let http: HttpTestingController;

  const onIt: LowPriorityPlayerDto[] = [{ userID: 7, name: 'Leaver', gamesLeft: 3 }, { userID: 8, name: null, gamesLeft: 1 }];
  const found: QuickSearchDto = {
    players: [{ userID: 9, name: 'Alice', kind: 'Xbox', matchedName: null, pastGamertag: null, years: '2024' }], teams: [], seasons: [],
  };

  const el = () => fixture.nativeElement as HTMLElement;
  const text = () => el().textContent!.replace(/\s+/g, ' ');
  const rows = () => Array.from(el().querySelectorAll('tbody tr')).map(r => Array.from(r.querySelectorAll('td')).map(td => td.textContent!.trim()));
  const buttonNamed = (name: string) => Array.from(el().querySelectorAll('button')).find(b => b.textContent!.trim().startsWith(name))!;
  const list = () => http.expectOne('/api/late-league/low-priority');

  beforeEach(() => {
    TestBed.configureTestingModule({
      imports: [LateLeagueLowPriorityComponent],
      providers: [provideHttpClient(), provideHttpClientTesting(), provideRouter([]), { provide: LiveService, useValue: { watch: () => () => undefined } }],
    });
    http = TestBed.inject(HttpTestingController);
    fixture = TestBed.createComponent(LateLeagueLowPriorityComponent);
    fixture.detectChanges();
  });

  afterEach(() => http.verify());

  it('lists who is on low priority, with the games each has left, linking to their profiles', () => {
    list().flush(onIt);
    fixture.detectChanges();
    expect(rows()).toEqual([['Leaver', '3', 'Take off'], ['User 8', '1', 'Take off']]);
    expect(el().querySelector('tbody a')!.getAttribute('href')).toBe('/profile/7');
  });

  it('says when nobody is on it, or it could not be loaded', () => {
    list().flush([]);
    fixture.detectChanges();
    expect(text()).toContain('Nobody is on low priority.');
  });

  it('says when the list could not be loaded', () => {
    list().flush('no', { status: 500, statusText: 'Server Error' });
    fixture.detectChanges();
    expect(text()).toContain('Low priority could not be loaded.');
  });

  it('takes a player off it, says so, and loads the list again', () => {
    list().flush(onIt);
    fixture.detectChanges();
    buttonNamed('Take off').click();
    const set = http.expectOne('/api/late-league/low-priority/7');
    expect(set.request.method).toBe('POST');
    expect(set.request.body).toEqual({ games: 0 });
    set.flush({ gamesLeft: 0, mmrForfeited: 0 });
    list().flush([onIt[1]]);
    fixture.detectChanges();
    expect(text()).toContain('Leaver is off low priority.');
    expect(rows()).toEqual([['User 8', '1', 'Take off']]);
  });

  it('finds a player, puts them on it for the games given, and reports the forfeit', () => {
    list().flush([]);
    fixture.componentInstance.query.set('Ali');
    fixture.detectChanges();
    http.expectOne(r => r.url === '/api/search' && r.params.get('q') === 'Ali').flush(found);
    fixture.detectChanges();
    buttonNamed('Alice').click();
    fixture.detectChanges();

    const games = el().querySelector<HTMLInputElement>('input[type="number"]')!;
    games.value = '5';
    games.dispatchEvent(new Event('input'));
    fixture.detectChanges();
    buttonNamed('Set low priority').click();

    const set = http.expectOne('/api/late-league/low-priority/9');
    expect(set.request.body).toEqual({ games: 5 });
    set.flush({ gamesLeft: 5, mmrForfeited: 20 });
    list().flush([{ userID: 9, name: 'Alice', gamesLeft: 5 }]);
    fixture.detectChanges();
    expect(text()).toContain('Alice is on low priority for 5 games. The game forfeited going on it cost 20 MMR.');
  });

  it('lets the staff change the player picked, and sets nothing for no games', () => {
    list().flush([]);
    fixture.componentInstance.query.set('Ali');
    fixture.detectChanges();
    http.expectOne(r => r.url === '/api/search').flush(found);
    fixture.detectChanges();
    buttonNamed('Alice').click();
    fixture.detectChanges();

    const games = el().querySelector<HTMLInputElement>('input[type="number"]')!;
    games.value = '';
    games.dispatchEvent(new Event('input'));
    fixture.detectChanges();
    expect(fixture.componentInstance.games.invalid).toBeTrue();
    fixture.componentInstance.set(new Event('submit'));
    http.expectNone(r => r.url.startsWith('/api/late-league/low-priority/'));

    buttonNamed('Change player').click();
    fixture.detectChanges();
    expect(fixture.componentInstance.picked()).toBeNull();
    // A fresh search, not the old text with nothing under it
    expect(fixture.componentInstance.query()).toBe('');
    expect(el().querySelector('input[type="number"]')).toBeNull();
  });

  it('keeps the player and games picked when setting them is refused, to try again', () => {
    list().flush([]);
    fixture.componentInstance.query.set('Ali');
    fixture.detectChanges();
    http.expectOne(r => r.url === '/api/search').flush(found);
    fixture.detectChanges();
    buttonNamed('Alice').click();
    fixture.detectChanges();
    fixture.componentInstance.games.setValue(5);
    fixture.detectChanges();
    buttonNamed('Set low priority').click();
    http.expectOne('/api/late-league/low-priority/9').flush('The server is down', { status: 500, statusText: 'Server Error' });
    fixture.detectChanges();
    expect(fixture.componentInstance.picked()?.userID).toBe(9);
    expect(fixture.componentInstance.games.value).toBe(5);
    expect(text()).toContain('The server is down');
  });

  it('offers only players who can queue: none from the archive alone', () => {
    list().flush([]);
    fixture.componentInstance.query.set('Ali');
    fixture.detectChanges();
    http.expectOne(r => r.url === '/api/search').flush({
      ...found, players: [...found.players, { userID: 10, name: 'Alicia', kind: 'Archive', matchedName: null, pastGamertag: null, years: '2010' }],
    });
    fixture.detectChanges();
    expect(fixture.componentInstance.candidates().map(c => c.userID)).toEqual([9]);
  });

  it('says why a change was refused, and keeps the list', () => {
    list().flush(onIt);
    fixture.detectChanges();
    buttonNamed('Take off').click();
    http.expectOne('/api/late-league/low-priority/7').flush(
      { title: 'Refused', detail: 'There is no such user' },
      { status: 404, statusText: 'Not Found', headers: { 'Content-Type': 'application/problem+json' } });
    fixture.detectChanges();
    expect(text()).toContain('There is no such user');
    expect(fixture.componentInstance.busy()).toBeFalse();
    expect(rows()).toHaveSize(2);
  });

  it('offers nobody when the search fails', () => {
    list().flush([]);
    fixture.componentInstance.query.set('Ali');
    fixture.detectChanges();
    http.expectOne(r => r.url === '/api/search').flush('no', { status: 500, statusText: 'Server Error' });
    fixture.detectChanges();
    expect(fixture.componentInstance.candidates()).toEqual([]);
  });

  it('searches nothing for a term too short', () => {
    list().flush([]);
    fixture.componentInstance.query.set('A');
    fixture.detectChanges();
    http.expectNone(r => r.url === '/api/search');
    expect(fixture.componentInstance.candidates()).toEqual([]);
  });

  it('says a change in words: off it, changed, or on it with its forfeit, one game in the singular', () => {
    list().flush([]);
    expect(said('Bob', 0, 0)).toBe('Bob is off low priority.');
    expect(said('Bob', 1, 0)).toBe('Bob is on low priority for 1 game.');
    expect(said('Bob', 2, 15)).toBe('Bob is on low priority for 2 games. The game forfeited going on it cost 15 MMR.');
  });
});

describe('LateLeagueLowPriorityComponent on the server', () => {
  it('loads and watches nothing: staff only, and live', () => {
    TestBed.configureTestingModule({
      imports: [LateLeagueLowPriorityComponent],
      providers: [provideHttpClient(), provideHttpClientTesting(), provideRouter([]), { provide: PLATFORM_ID, useValue: 'server' },
        { provide: LiveService, useValue: { watch: () => () => undefined } }],
    });
    const http = TestBed.inject(HttpTestingController);
    const fixture = TestBed.createComponent(LateLeagueLowPriorityComponent);
    fixture.detectChanges();
    http.expectNone('/api/late-league/low-priority');
    expect(fixture.componentInstance.players()).toBeNull();
    http.verify();
  });
});
