import { ComponentFixture, TestBed } from '@angular/core/testing';
import { PLATFORM_ID } from '@angular/core';
import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { provideRouter } from '@angular/router';
import { LiveService } from '@core/live/live.service';
import type { QuickSearchDto, StaffQueuedPlayerDto } from '@api/models';
import { LateLeagueStaffQueueComponent } from './lateLeagueStaffQueue.component';

describe('LateLeagueStaffQueueComponent', () => {
  let fixture: ComponentFixture<LateLeagueStaffQueueComponent>;
  let http: HttpTestingController;

  const queued: StaffQueuedPlayerDto[] = [
    { userID: 7, name: 'Leaver', joinedAt: '2026-12-02T12:00:00Z', mmr: 1010, isLowPriority: false },
    { userID: 8, name: null, joinedAt: '2026-12-02T12:05:00Z', mmr: 990, isLowPriority: true },
  ];
  const found: QuickSearchDto = {
    players: [{ userID: 9, name: 'Alice', kind: 'Xbox', matchedName: null, pastGamertag: null, years: '2024' }], teams: [], seasons: [],
  };

  const el = () => fixture.nativeElement as HTMLElement;
  const text = () => el().textContent!.replace(/\s+/g, ' ');
  const rows = () => Array.from(el().querySelectorAll('tbody tr')).map(r => Array.from(r.querySelectorAll('td')).map(td => td.textContent!.trim()));
  const buttonNamed = (name: string) => Array.from(el().querySelectorAll('button')).find(b => b.textContent!.trim().startsWith(name))!;
  const list = () => http.expectOne('/api/late-league/staff/queue');

  beforeEach(() => {
    TestBed.configureTestingModule({
      imports: [LateLeagueStaffQueueComponent],
      providers: [provideHttpClient(), provideHttpClientTesting(), provideRouter([]), { provide: LiveService, useValue: { watch: () => () => undefined } }],
    });
    http = TestBed.inject(HttpTestingController);
    fixture = TestBed.createComponent(LateLeagueStaffQueueComponent);
    fixture.detectChanges();
  });

  afterEach(() => http.verify());

  it('lists who is queued in the order the API sends (matching order), low priority marked, linking to their profiles', () => {
    list().flush(queued);
    fixture.detectChanges();
    expect(rows().map(r => [r[0], r[1], r[3]])).toEqual([['Leaver', '1010', 'Take off'], ['User 8 · low priority', '990', 'Take off']]);
    expect(el().querySelector('tbody a')!.getAttribute('href')).toBe('/profile/7');
  });

  it('says when nobody is queued, or the queue could not be loaded', () => {
    list().flush([]);
    fixture.detectChanges();
    expect(text()).toContain('Nobody is in the queue.');
  });

  it('says when the queue could not be loaded', () => {
    list().flush('no', { status: 500, statusText: 'Server Error' });
    fixture.detectChanges();
    expect(text()).toContain('The queue could not be loaded.');
  });

  it('takes a player off the queue and loads it again', () => {
    list().flush(queued);
    fixture.detectChanges();
    buttonNamed('Take off').click();
    const remove = http.expectOne('/api/late-league/staff/queue/7/remove');
    expect(remove.request.method).toBe('POST');
    remove.flush(null, { status: 204, statusText: 'No Content' });
    list().flush([queued[1]]);
    fixture.detectChanges();
    expect(text()).toContain('Leaver is off the queue.');
    expect(rows()).toHaveSize(1);
  });

  it('finds a player and adds them to the queue', () => {
    list().flush([]);
    fixture.componentInstance.query.set('Ali');
    fixture.detectChanges();
    http.expectOne(r => r.url === '/api/search' && r.params.get('q') === 'Ali').flush(found);
    fixture.detectChanges();
    buttonNamed('Alice').click();
    const add = http.expectOne('/api/late-league/staff/queue/9/add');
    expect(add.request.method).toBe('POST');
    add.flush(null, { status: 204, statusText: 'No Content' });
    list().flush([{ userID: 9, name: 'Alice', joinedAt: '2026-12-02T12:10:00Z', mmr: 1000 }]);
    fixture.detectChanges();
    expect(text()).toContain('Alice is in the queue.');
    expect(fixture.componentInstance.query()).toBe('');
  });

  it('says why a player could not be added', () => {
    list().flush([]);
    fixture.componentInstance.query.set('Ali');
    fixture.detectChanges();
    http.expectOne(r => r.url === '/api/search').flush(found);
    fixture.detectChanges();
    buttonNamed('Alice').click();
    http.expectOne('/api/late-league/staff/queue/9/add').flush({ status: 409, title: 'Conflict', detail: 'They are banned from the queue' }, { status: 409, statusText: 'Conflict' });
    list().flush([]);
    fixture.detectChanges();
    expect(text()).toContain('They are banned from the queue');
  });

  it('searches nothing for a term too short', () => {
    list().flush([]);
    fixture.componentInstance.query.set('A');
    fixture.detectChanges();
    http.expectNone(r => r.url === '/api/search');
    expect(fixture.componentInstance.candidates()).toEqual([]);
  });

  it('asks before clearing the queue, and keeps it when told no', () => {
    list().flush(queued);
    fixture.detectChanges();
    buttonNamed('Clear the queue').click();
    fixture.detectChanges();
    expect(text()).toContain('Take all 2 players off the queue?');
    buttonNamed('No, keep it').click();
    fixture.detectChanges();
    http.expectNone('/api/late-league/staff/queue/clear');
    expect(buttonNamed('Clear the queue')).toBeDefined();
  });

  it('clears the queue once confirmed, says how many, and loads it again', () => {
    list().flush(queued);
    fixture.detectChanges();
    buttonNamed('Clear the queue').click();
    fixture.detectChanges();
    buttonNamed('Yes, clear the queue').click();
    const clear = http.expectOne('/api/late-league/staff/queue/clear');
    expect(clear.request.method).toBe('POST');
    clear.flush({ removed: 2 });
    list().flush([]);
    fixture.detectChanges();
    expect(text()).toContain('The queue is cleared: 2 players taken off it.');
    expect(text()).toContain('Nobody is in the queue.');
  });

  it('says one player in the singular', () => {
    list().flush([queued[0]]);
    fixture.detectChanges();
    buttonNamed('Clear the queue').click();
    fixture.detectChanges();
    expect(text()).toContain('Take all 1 player off the queue?');
    buttonNamed('Yes, clear the queue').click();
    http.expectOne('/api/late-league/staff/queue/clear').flush({ removed: 1 });
    list().flush([]);
    fixture.detectChanges();
    expect(text()).toContain('1 player taken off it.');
  });
});

describe('LateLeagueStaffQueueComponent on the server', () => {
  it('loads and watches nothing: staff only, and live', () => {
    TestBed.configureTestingModule({
      imports: [LateLeagueStaffQueueComponent],
      providers: [provideHttpClient(), provideHttpClientTesting(), provideRouter([]), { provide: PLATFORM_ID, useValue: 'server' },
        { provide: LiveService, useValue: { watch: () => () => undefined } }],
    });
    const http = TestBed.inject(HttpTestingController);
    const fixture = TestBed.createComponent(LateLeagueStaffQueueComponent);
    fixture.componentInstance.query.set('Ali');
    fixture.detectChanges();
    http.expectNone('/api/late-league/staff/queue');
    http.expectNone(r => r.url === '/api/search');
    expect(fixture.componentInstance.players()).toBeNull();
    http.verify();
  });
});
