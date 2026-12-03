import { provideHttpClient, withXhr } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { signal } from '@angular/core';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import { provideRouter } from '@angular/router';
import type { LateLeagueEventDto, LateLeagueEventListDto } from '@api/models';
import { AccountService } from '@core/auth/account.service';
import { LateLeagueEventsComponent } from './lateLeagueEvents.component';

const event = (id: number, name: string, overrides: Partial<LateLeagueEventDto> = {}): LateLeagueEventDto => ({
  lateLeagueEventID: id, name, description: null, startsAt: '2026-12-01T00:00:00Z', endsAt: '2026-12-08T00:00:00Z', metric: 'Wins', minGames: 3,
  medalID: null, medalName: null, phase: 'Current', canDelete: false, ...overrides,
});

describe('LateLeagueEventsComponent', () => {
  let fixture: ComponentFixture<LateLeagueEventsComponent>;
  let http: HttpTestingController;
  const organizer = signal(false);
  const sysAdmin = signal(false);
  const el = () => fixture.nativeElement as HTMLElement;

  beforeEach(() => {
    organizer.set(false);
    sysAdmin.set(false);
    TestBed.configureTestingModule({
      providers: [
        provideHttpClient(withXhr()), provideHttpClientTesting(), provideRouter([]),
        { provide: AccountService, useValue: { isEventOrganizer: organizer, isSysAdmin: sysAdmin } },
      ],
    });
    fixture = TestBed.createComponent(LateLeagueEventsComponent);
    http = TestBed.inject(HttpTestingController);
    fixture.detectChanges();
  });

  afterEach(() => http.verify());

  async function answer(list: LateLeagueEventListDto): Promise<void> {
    http.expectOne('/api/late-league/events').flush(list);
    await fixture.whenStable();
  }

  it('shows a skeleton, then the current, upcoming and past events, each linking to its page', async () => {
    expect(el().querySelector('app-skeleton')).not.toBeNull();

    await answer({
      current: [event(1, 'Winter wins')],
      upcoming: [event(2, 'Spring medals', { phase: 'Upcoming', metric: 'Medal', medalName: 'Killing Spree' })],
      past: [event(3, 'Autumn kills', { phase: 'Past', metric: 'Kills' })],
    });

    expect(el().querySelector('app-skeleton')).toBeNull();
    expect(Array.from(el().querySelectorAll('h3')).map(h => h.textContent!.trim())).toEqual(['Current', 'Upcoming', 'Past']);
    expect(Array.from(el().querySelectorAll('li')).map(li => li.querySelector('a')!.getAttribute('href'))).toEqual([
      '/late-league/events/1', '/late-league/events/2', '/late-league/events/3',
    ]);
    const rows = Array.from(el().querySelectorAll('li')).map(li => li.textContent!.replace(/\s+/g, ' ').trim());
    expect(rows[0]).toContain('Winter wins');
    expect(rows[0]).toContain('Wins');
    // Midnight UTC on Dec 1 to Dec 8 is the evening before each, in league time
    expect(rows[0]).toContain('Nov 30 – Dec 7, 2026');
    expect(rows[1]).toContain('Medal: Killing Spree');
    expect(rows[2]).toContain('Kills');
  });

  it('leaves out a heading with no events under it', async () => {
    await answer({ current: [], upcoming: [event(2, 'Soon', { phase: 'Upcoming' })], past: [] });

    expect(Array.from(el().querySelectorAll('h3')).map(h => h.textContent!.trim())).toEqual(['Upcoming']);
    expect(el().textContent).not.toContain('There are no events yet.');
  });

  it('says when there are none', async () => {
    await answer({ current: [], upcoming: [], past: [] });

    expect(el().textContent).toContain('There are no events yet.');
    expect(el().querySelector('ul')).toBeNull();
  });

  it('says when the events failed to load', async () => {
    http.expectOne('/api/late-league/events').flush('x', { status: 500, statusText: 'Server Error' });
    await fixture.whenStable();

    expect(el().querySelector('[role="alert"]')!.textContent).toContain('Failed to load the events');
  });

  it('offers a new event to commissioners and sysadmins alone', async () => {
    await answer({ current: [], upcoming: [], past: [] });
    expect(el().querySelector('a[href="/late-league/events/new"]')).toBeNull();

    organizer.set(true);
    await fixture.whenStable();
    expect(el().querySelector('a[href="/late-league/events/new"]')).not.toBeNull();

    organizer.set(false);
    sysAdmin.set(true);
    await fixture.whenStable();
    expect(el().querySelector('a[href="/late-league/events/new"]')).not.toBeNull();
  });
});
