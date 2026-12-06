import { ComponentFixture, TestBed } from '@angular/core/testing';
import { PLATFORM_ID } from '@angular/core';
import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { provideRouter } from '@angular/router';
import { LiveService } from '@core/live/live.service';
import type { StaffMatchDto } from '@api/models';
import { LateLeagueStaffMatchesComponent } from './lateLeagueStaffMatches.component';
import { chooseOption, optionLabels, selectedText } from '@shared/testing/matSelect';

describe('LateLeagueStaffMatchesComponent', () => {
  let fixture: ComponentFixture<LateLeagueStaffMatchesComponent>;
  let http: HttpTestingController;

  const match: StaffMatchDto = {
    matchID: 12, startedAt: '2026-12-02T12:00:00Z',
    home: [{ userID: 1, name: 'Alice', mmr: 1010, kicked: false }, { userID: 2, name: null, mmr: 990, kicked: true }],
    away: [{ userID: 3, name: 'Carol', mmr: 1000, kicked: false }, { userID: 4, name: 'Dave', mmr: 1020, kicked: false }],
  };

  const el = () => fixture.nativeElement as HTMLElement;
  const text = () => el().textContent!.replace(/\s+/g, ' ');
  const buttonNamed = (name: string) => Array.from(el().querySelectorAll('button')).find(b => b.textContent!.trim() === name)!;
  const list = () => http.expectOne('/api/late-league/staff/matches');
  const selectIn = (side: string) => el().querySelector(`mat-select[aria-label^="${side}"]`)!;
  const choose = (select: Element, label: string) => chooseOption(fixture, select, label);

  beforeEach(() => {
    TestBed.configureTestingModule({
      imports: [LateLeagueStaffMatchesComponent],
      providers: [provideHttpClient(), provideHttpClientTesting(), provideRouter([]), { provide: LiveService, useValue: { watch: () => () => undefined } }],
    });
    http = TestBed.inject(HttpTestingController);
    fixture = TestBed.createComponent(LateLeagueStaffMatchesComponent);
    fixture.detectChanges();
  });

  afterEach(() => http.verify());

  it('lists each match with its players by side, a kicked one marked, linking to their profiles', () => {
    list().flush([match]);
    fixture.detectChanges();
    expect(text()).toContain('Match #12');
    expect(Array.from(el().querySelectorAll('.staff-match__players li')).map(li => li.textContent!.replace(/\s+/g, ' ').trim())).toEqual([
      'Alice (1010 MMR)', 'User 2 (990 MMR) kicked', 'Carol (1000 MMR)', 'Dave (1020 MMR)',
    ]);
    expect(el().querySelector('.staff-match__players a')!.getAttribute('href')).toBe('/profile/1');
  });

  it('says when no match is being played, or they could not be loaded', () => {
    list().flush([]);
    fixture.detectChanges();
    expect(text()).toContain('No Late League match is being played.');
  });

  it('says when the matches could not be loaded', () => {
    list().flush('no', { status: 500, statusText: 'Server Error' });
    fixture.detectChanges();
    expect(text()).toContain('The matches could not be loaded.');
  });

  it('ends a match with the side that won, says so, and loads the matches again', () => {
    list().flush([match]);
    fixture.detectChanges();
    buttonNamed('End as Away win').click();
    fixture.detectChanges();
    expect(text()).toContain('End this match as an Away win?');
    http.expectNone('/api/late-league/staff/matches/12/end');
    buttonNamed('Yes, end as Away win').click();
    const end = http.expectOne('/api/late-league/staff/matches/12/end');
    expect(end.request.method).toBe('POST');
    expect(end.request.body).toEqual({ winner: 'Away' });
    end.flush({ requeued: 0 });
    list().flush([]);
    fixture.detectChanges();
    expect(text()).toContain('Match #12 ended: Away won, decided by staff.');
    expect(text()).toContain('No Late League match is being played.');
  });

  it('calls a match off, with or without its players back in the queue', () => {
    list().flush([match]);
    fixture.detectChanges();

    buttonNamed('Cancel match').click();
    fixture.detectChanges();
    buttonNamed('Yes, cancel the match').click();
    const plain = http.expectOne('/api/late-league/staff/matches/12/cancel');
    expect(plain.request.body).toEqual({ requeue: false });
    plain.flush({ requeued: 0 });
    list().flush([match]);
    fixture.detectChanges();
    expect(text()).toContain('Match #12 canceled.');

    buttonNamed('Cancel and requeue players').click();
    fixture.detectChanges();
    buttonNamed('Yes, cancel and requeue players').click();
    const requeue = http.expectOne('/api/late-league/staff/matches/12/cancel');
    expect(requeue.request.body).toEqual({ requeue: true });
    requeue.flush({ requeued: 3 });
    list().flush([match]);
    fixture.detectChanges();
    expect(text()).toContain('3 players back at the front of the queue.');
  });

  it('asks before ending or canceling a match, and does nothing when told no', () => {
    list().flush([match]);
    fixture.detectChanges();
    for (const name of ['End as Home win', 'End as Away win', 'Cancel match', 'Cancel and requeue players']) {
      buttonNamed(name).click();
      fixture.detectChanges();
      expect(text()).toContain('No, keep it');
      buttonNamed('No, keep it').click();
      fixture.detectChanges();
    }
    http.expectNone(r => r.url.startsWith('/api/late-league/staff/matches/12/'));
    expect(buttonNamed('End as Home win')).toBeDefined();
  });

  it('says one player back in the singular', () => {
    list().flush([match]);
    fixture.detectChanges();
    buttonNamed('Cancel and requeue players').click();
    fixture.detectChanges();
    buttonNamed('Yes, cancel and requeue players').click();
    http.expectOne('/api/late-league/staff/matches/12/cancel').flush({ requeued: 1 });
    list().flush([match]);
    fixture.detectChanges();
    expect(text()).toContain('1 player back at the front of the queue.');
  });

  it('swaps the two players picked, one of each side, and never offers a kicked one', async () => {
    list().flush([match]);
    fixture.detectChanges();
    expect(optionLabels(fixture, selectIn('Home'))).toEqual(['Home player', 'Alice']);
    expect(await selectedText(fixture, selectIn('Home'))).toBe('Home player');
    expect(selectIn('Away').getAttribute('aria-label')).toBe('Away player to swap in match 12');
    expect(buttonNamed('Swap sides').disabled).toBeTrue();

    choose(selectIn('Home'), 'Alice');
    expect(buttonNamed('Swap sides').disabled).toBeTrue();
    choose(selectIn('Away'), 'Dave');
    expect(buttonNamed('Swap sides').disabled).toBeFalse();
    buttonNamed('Swap sides').click();

    const swap = http.expectOne('/api/late-league/staff/matches/12/swap');
    expect(swap.request.body).toEqual({ userID: 1, otherUserID: 4 });
    swap.flush(null, { status: 204, statusText: 'No Content' });
    list().flush([match]);
    fixture.detectChanges();
    expect(text()).toContain('Swapped the two players in match #12.');
    expect(buttonNamed('Swap sides').disabled).toBeTrue();
    expect(await selectedText(fixture, selectIn('Home'))).toBe('Home player');
  });

  it('does not swap with a side left empty, or after a player is unpicked', () => {
    list().flush([match]);
    fixture.detectChanges();
    fixture.componentInstance.swap(12);
    choose(selectIn('Home'), 'Alice');
    choose(selectIn('Home'), 'Home player');
    expect(fixture.componentInstance.canSwap(12)).toBeFalse();
  });

  it("says why a change was refused, and loads the matches again: it may be over", () => {
    list().flush([match]);
    fixture.detectChanges();
    buttonNamed('End as Home win').click();
    fixture.detectChanges();
    buttonNamed('Yes, end as Home win').click();
    http.expectOne('/api/late-league/staff/matches/12/end').flush({ status: 409, title: 'Conflict', detail: 'That match is over already' }, { status: 409, statusText: 'Conflict' });
    list().flush([]);
    fixture.detectChanges();
    expect(text()).toContain('That match is over already');
  });
});

describe('LateLeagueStaffMatchesComponent on the server', () => {
  it('loads and watches nothing: staff only, and live', () => {
    TestBed.configureTestingModule({
      imports: [LateLeagueStaffMatchesComponent],
      providers: [provideHttpClient(), provideHttpClientTesting(), provideRouter([]), { provide: PLATFORM_ID, useValue: 'server' },
        { provide: LiveService, useValue: { watch: () => () => undefined } }],
    });
    const http = TestBed.inject(HttpTestingController);
    const fixture = TestBed.createComponent(LateLeagueStaffMatchesComponent);
    fixture.detectChanges();
    http.expectNone('/api/late-league/staff/matches');
    expect(fixture.componentInstance.matches()).toBeNull();
    http.verify();
  });
});
