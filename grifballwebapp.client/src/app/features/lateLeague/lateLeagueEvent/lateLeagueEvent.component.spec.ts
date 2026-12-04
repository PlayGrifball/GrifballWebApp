import { provideHttpClient, withXhr } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { signal } from '@angular/core';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import { provideRouter, Router } from '@angular/router';
import type { LateLeagueEventDetailDto, LateLeagueEventDto, LateLeagueEventStandingDto } from '@api/models';
import { AccountService } from '@core/auth/account.service';
import { LateLeagueEventComponent } from './lateLeagueEvent.component';

const event = (overrides: Partial<LateLeagueEventDto> = {}): LateLeagueEventDto => ({
  lateLeagueEventID: 4, name: 'Winter wins', description: 'Most wins in a week', startsAt: '2026-12-01T00:00:00Z', endsAt: '2026-12-08T00:00:00Z',
  metric: 'Wins', minGames: 3, medalID: null, medalName: null, phase: 'Current', canDelete: false, ...overrides,
});
const standing = (userID: number, gamertag: string, rank: number | null, value: number, overrides: Partial<LateLeagueEventStandingDto> = {}): LateLeagueEventStandingDto => ({
  rank, userID, gamertag, games: 5, wins: 3, losses: 2, value, ...overrides,
});

describe('LateLeagueEventComponent', () => {
  let fixture: ComponentFixture<LateLeagueEventComponent>;
  let http: HttpTestingController;
  const organizer = signal(false);
  const sysAdmin = signal(false);
  const el = () => fixture.nativeElement as HTMLElement;
  const rows = () => Array.from(el().querySelectorAll('tbody tr')).map(r => Array.from(r.querySelectorAll('td')).map(td => td.textContent!.trim()));

  beforeEach(() => {
    organizer.set(false);
    sysAdmin.set(false);
    TestBed.configureTestingModule({
      providers: [
        provideHttpClient(withXhr()), provideHttpClientTesting(), provideRouter([]),
        { provide: AccountService, useValue: { isEventOrganizer: organizer, isSysAdmin: sysAdmin } },
      ],
    });
    fixture = TestBed.createComponent(LateLeagueEventComponent);
    fixture.componentRef.setInput('eventID', '4');
    http = TestBed.inject(HttpTestingController);
    fixture.detectChanges();
  });

  afterEach(() => http.verify());

  async function answer(detail: LateLeagueEventDetailDto): Promise<void> {
    http.expectOne('/api/late-league/events/4').flush(detail);
    await fixture.whenStable();
  }

  it('shows what the event ranks by and when, and its standings with each metric value', async () => {
    expect(el().querySelector('app-skeleton')).not.toBeNull();

    await answer({ event: event(), standings: [standing(1, 'Alice', 1, 5), standing(2, 'Bob', 2, 3)] });

    expect(el().querySelector('h1')!.textContent!.trim()).toBe('Winter wins');
    expect(el().querySelector('.intro')!.textContent).toBe('Most wins in a week');
    const facts = el().querySelector('.facts')!.textContent!.replace(/\s+/g, ' ');
    expect(facts).toContain('Ranked by Wins');
    expect(facts).toContain('a minimum of 3 games');
    // Midnight UTC on Dec 1 is the evening before in league time
    expect(facts).toContain('Nov 30, 2026, 7:00 PM EST – Dec 7, 2026, 7:00 PM EST (league time)');
    expect(Array.from(el().querySelectorAll('thead th')).map(th => th.textContent!.trim())).toEqual(['Rank', 'Player', 'Games', 'W-L', 'Wins']);
    expect(rows()).toEqual([['1', 'Alice', '5', '3-2', '5'], ['2', 'Bob', '5', '3-2', '3']]);
    expect(el().querySelector('tbody a')!.getAttribute('href')).toBe('/profile/1');
    expect(el().querySelector('.note')).toBeNull();
  });

  it('lists the players below the minimum games after the ranked ones, unranked, with a note', async () => {
    await answer({ event: event(), standings: [standing(1, 'Alice', 1, 5), standing(3, 'Cara', null, 9, { games: 1 })] });

    expect(rows()[1]).toEqual(['-', 'Cara', '1', '3-2', '9']);
    expect(el().querySelector('tbody tr:nth-child(2)')!.classList).toContain('unranked');
    expect(el().querySelector('.note')!.textContent).toContain('fewer than 3 games');
  });

  it("writes a value as its metric shows it, naming a medal event's medal", async () => {
    await answer({
      event: event({ metric: 'Medal', medalName: 'Killing Spree', minGames: 0 }),
      standings: [standing(1, 'Alice', 1, 12)],
    });

    expect(el().querySelector('.facts')!.textContent).toContain('Ranked by Medal: Killing Spree');
    expect(el().querySelector('.facts')!.textContent).toContain('no minimum games');
    expect(el().querySelector('thead th:last-child')!.textContent!.trim()).toBe('Medal');
  });

  it('says when no game has counted yet', async () => {
    await answer({ event: event({ phase: 'Upcoming' }), standings: [] });

    expect(el().querySelector('table')).toBeNull();
    expect(el().textContent).toContain('No games have counted for this event yet.');
  });

  it('says when there is no such event', async () => {
    http.expectOne('/api/late-league/events/4').flush({ title: 'Not found' }, { status: 404, statusText: 'Not Found' });
    await fixture.whenStable();
    expect(el().textContent).toContain('There is no such event.');
  });

  it('says when it failed to load', async () => {
    http.expectOne('/api/late-league/events/4').flush('x', { status: 500, statusText: 'Server Error' });
    await fixture.whenStable();

    expect(el().querySelector('[role="alert"]')!.textContent).toContain('Failed to load the event');
  });

  it('offers staff alone to edit it, and to delete it before it starts', async () => {
    await answer({ event: event({ phase: 'Upcoming', canDelete: true }), standings: [] });
    expect(el().querySelector('a[href="/late-league/events/4/edit"]')).toBeNull();
    expect(el().querySelector('button')).toBeNull();

    sysAdmin.set(true);
    await fixture.whenStable();
    expect(el().querySelector('a[href="/late-league/events/4/edit"]')).not.toBeNull();
    expect(el().querySelector('button')!.textContent).toContain('Delete');
  });

  it('offers no delete once it has started', async () => {
    organizer.set(true);
    await answer({ event: event({ canDelete: false }), standings: [] });

    expect(el().querySelector('a[href="/late-league/events/4/edit"]')).not.toBeNull();
    expect(el().querySelector('button')).toBeNull();
  });

  it('deletes it once sure, and goes back to Late League', async () => {
    organizer.set(true);
    await answer({ event: event({ phase: 'Upcoming', canDelete: true }), standings: [] });
    const navigate = spyOn(TestBed.inject(Router), 'navigate').and.resolveTo(true);
    spyOn(window, 'confirm').and.returnValues(false, true);

    el().querySelector('button')!.click();
    http.expectNone('/api/late-league/events/4/delete');
    el().querySelector('button')!.click();
    http.expectOne({ method: 'POST', url: '/api/late-league/events/4/delete' }).flush(null, { status: 204, statusText: 'No Content' });

    expect(navigate).toHaveBeenCalledWith(['/late-league']);
  });

  it('says why a delete was refused', async () => {
    organizer.set(true);
    await answer({ event: event({ phase: 'Upcoming', canDelete: true }), standings: [] });
    spyOn(window, 'confirm').and.returnValue(true);

    el().querySelector('button')!.click();
    http.expectOne('/api/late-league/events/4/delete').flush({ detail: "An event that has started can't be deleted." }, { status: 400, statusText: 'Bad Request' });
    await fixture.whenStable();

    expect(el().querySelector('[role="alert"]')!.textContent).toContain("can't be deleted");
  });
});
