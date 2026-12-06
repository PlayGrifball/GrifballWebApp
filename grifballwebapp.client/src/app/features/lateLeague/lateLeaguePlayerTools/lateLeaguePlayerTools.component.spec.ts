import { ComponentFixture, TestBed } from '@angular/core/testing';
import { PLATFORM_ID } from '@angular/core';
import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { provideRouter } from '@angular/router';
import type { MmrAdjustmentDto, PlayerStrikeDto, QuickSearchDto } from '@api/models';
import { LateLeaguePlayerToolsComponent } from './lateLeaguePlayerTools.component';
import { LateLeaguePlayerToolsStore } from './lateLeaguePlayerTools.store';
import { chooseOption } from '@shared/testing/matSelect';

describe('LateLeaguePlayerToolsComponent', () => {
  let fixture: ComponentFixture<LateLeaguePlayerToolsComponent>;
  let http: HttpTestingController;

  const found: QuickSearchDto = {
    players: [{ userID: 9, name: 'Alice', kind: 'Xbox', matchedName: null, pastGamertag: null, years: '2024' }], teams: [], seasons: [],
  };
  const strike = (strikeID: number, overrides: Partial<PlayerStrikeDto> = {}): PlayerStrikeDto => ({
    strikeID, userID: 9, reason: 'Left a match', givenAt: '2026-12-01T10:00:00Z', givenByUserID: 1, givenByName: 'Staffer', banKind: 'UntilLifted',
    banEndsAt: null, banInForce: true, liftedAt: null, liftedByName: null, ...overrides,
  });
  const adjustment: MmrAdjustmentDto = {
    adjustmentID: 1, userID: 9, change: -50, mmrBefore: 1050, mmrAfter: 1000, reason: 'Smurf', byUserID: 1, byName: 'Staffer', at: '2026-12-01T11:00:00Z',
  };

  const el = () => fixture.nativeElement as HTMLElement;
  const text = () => el().textContent!.replace(/\s+/g, ' ');
  const buttonNamed = (name: string) => Array.from(el().querySelectorAll('button')).find(b => b.textContent!.trim().startsWith(name))!;
  const strikes = () => http.expectOne('/api/late-league/staff/players/9/strikes');
  const adjustments = () => http.expectOne('/api/late-league/staff/players/9/mmr-adjustments');
  const type = (selector: string, value: string, event = 'input') => {
    const field = el().querySelector<HTMLInputElement | HTMLTextAreaElement>(selector)!;
    field.value = value;
    field.dispatchEvent(new Event(event));
    fixture.detectChanges();
  };

  /** Picks how long the strike's ban lasts. */
  const ban = (label: string) => chooseOption(fixture, el().querySelector('mat-select[formcontrolname="ban"]')!, label);

  /** Finds Alice and picks her, answering her two lists. */
  const pickAlice = (list: PlayerStrikeDto[] = [], history: MmrAdjustmentDto[] = []) => {
    fixture.componentInstance.query.set('Ali');
    fixture.detectChanges();
    http.expectOne(r => r.url === '/api/search' && r.params.get('q') === 'Ali').flush(found);
    fixture.detectChanges();
    buttonNamed('Alice').click();
    strikes().flush(list);
    adjustments().flush(history);
    fixture.detectChanges();
  };

  beforeEach(() => {
    TestBed.configureTestingModule({
      imports: [LateLeaguePlayerToolsComponent],
      providers: [provideHttpClient(), provideHttpClientTesting(), provideRouter([])],
    });
    http = TestBed.inject(HttpTestingController);
    fixture = TestBed.createComponent(LateLeaguePlayerToolsComponent);
    fixture.detectChanges();
  });

  afterEach(() => http.verify());

  it('asks for a player first, and searches nothing for a term too short', () => {
    fixture.componentInstance.query.set('A');
    fixture.detectChanges();
    http.expectNone(r => r.url === '/api/search');
    expect(text()).toContain('Find a player');
    expect(fixture.componentInstance.candidates()).toEqual([]);
  });

  it("shows the picked player's strikes and adjustments", () => {
    pickAlice([strike(1), strike(2, { banKind: 'ForATime', banEndsAt: '2026-12-03T10:00:00Z', banInForce: false }), strike(3, { banKind: 'None', banInForce: false }),
      strike(4, { liftedAt: '2026-12-01T12:00:00Z', liftedByName: 'Other', banInForce: false })], [adjustment]);
    const rows = Array.from(el().querySelectorAll('tbody tr')).map(r => Array.from(r.querySelectorAll('td')).map(td => td.textContent!.replace(/\s+/g, ' ').trim()));
    expect(rows).toEqual([
      ['Dec 1, 2026', 'Staffer', 'Left a match', 'Banned until lifted', 'Lift ban'],
      ['Dec 1, 2026', 'Staffer', 'Left a match', 'Ban ended until Dec 3, 10:00 UTC', ''],
      ['Dec 1, 2026', 'Staffer', 'Left a match', 'No ban', ''],
      ['Dec 1, 2026', 'Staffer', 'Left a match', 'Lifted by Other', ''],
      ['Dec 1, 2026', '-50', '1050 → 1000', 'Smurf', 'Staffer'],
    ]);
  });

  it('says when there are no strikes or adjustments, and a ban in force for a time', () => {
    pickAlice([strike(1, { banKind: 'ForATime', banEndsAt: '2026-12-03T10:00:00Z', givenByName: null })]);
    expect(text()).toContain('No adjustments.');
    expect(text()).toContain('Staff');
    expect(text()).toContain('Banned until Dec 3, 10:00 UTC');
  });

  it('says when a player has no strikes', () => {
    pickAlice();
    expect(text()).toContain('No strikes.');
  });

  it('says when the history could not be loaded', () => {
    fixture.componentInstance.query.set('Ali');
    fixture.detectChanges();
    http.expectOne(r => r.url === '/api/search').flush(found);
    fixture.detectChanges();
    buttonNamed('Alice').click();
    strikes().flush('no', { status: 500, statusText: 'Server Error' });
    adjustments().flush('no', { status: 500, statusText: 'Server Error' });
    fixture.detectChanges();
    expect(text()).toContain("The player's history could not be loaded.");
  });

  it('gives a strike with no ban', () => {
    pickAlice();
    expect(buttonNamed('Give strike').disabled).toBeTrue();
    type('textarea', '  Be on time  ');
    expect(buttonNamed('Give strike').disabled).toBeFalse();
    buttonNamed('Give strike').click();
    const give = http.expectOne('/api/late-league/staff/players/9/strikes');
    expect(give.request.method).toBe('POST');
    expect(give.request.body).toEqual({ reason: 'Be on time', ban: 'None', banHours: null });
    give.flush(strike(5, { banKind: 'None', banInForce: false }));
    strikes().flush([]);
    adjustments().flush([]);
    fixture.detectChanges();
    expect(text()).toContain('Alice has a strike, with no ban.');
  });

  it('gives a ban of some hours, or of days as hours, needing an amount', () => {
    pickAlice();
    type('textarea', 'No show');
    ban('For some hours');
    type('input[type="number"]', '0');
    expect(buttonNamed('Give strike').disabled).toBeTrue();
    type('input[type="number"]', '6');
    buttonNamed('Give strike').click();
    const hours = http.expectOne('/api/late-league/staff/players/9/strikes');
    expect(hours.request.body).toEqual({ reason: 'No show', ban: 'ForATime', banHours: 6 });
    hours.flush(strike(5, { banKind: 'ForATime', banEndsAt: '2026-12-02T18:00:00Z' }));
    strikes().flush([]);
    adjustments().flush([]);
    fixture.detectChanges();
    expect(text()).toContain('Alice has a strike and is banned from the queue.');

    type('textarea', 'Again');
    ban('For some days');
    type('input[type="number"]', '2');
    buttonNamed('Give strike').click();
    const days = http.expectOne('/api/late-league/staff/players/9/strikes');
    expect(days.request.body).toEqual({ reason: 'Again', ban: 'ForATime', banHours: 48 });
    days.flush(strike(6, { banKind: 'ForATime' }));
    strikes().flush([]);
    adjustments().flush([]);
  });

  it('refuses a ban of more than a year, or gives one until lifted', () => {
    pickAlice();
    type('textarea', 'Trolling');
    ban('For some days');
    type('input[type="number"]', '366');
    expect(buttonNamed('Give strike').disabled).toBeTrue();
    ban('Until lifted');
    expect(el().querySelector('input[type="number"][min="1"]')).toBeNull();
    buttonNamed('Give strike').click();
    const give = http.expectOne('/api/late-league/staff/players/9/strikes');
    expect(give.request.body).toEqual({ reason: 'Trolling', ban: 'UntilLifted', banHours: null });
    give.flush(strike(7));
    strikes().flush([strike(7)]);
    adjustments().flush([]);
    fixture.detectChanges();
    expect(text()).toContain('banned from the queue until it is lifted.');
  });

  it('gives nothing without a reason', () => {
    pickAlice();
    el().querySelector('form')!.dispatchEvent(new Event('submit'));
    http.expectNone('/api/late-league/staff/players/9/strikes');
    expect(fixture.componentInstance.strikeForm.invalid).toBeTrue();
  });

  it('keeps what was typed for a strike the API refuses, and clears it once one is saved', () => {
    pickAlice();
    type('textarea', 'No show');
    ban('For some hours');
    type('input[type="number"]', '6');
    buttonNamed('Give strike').click();
    http.expectOne('/api/late-league/staff/players/9/strikes').flush({ status: 500, title: 'Error' }, { status: 500, statusText: 'Server Error' });
    fixture.detectChanges();
    expect(fixture.componentInstance.strikeForm.getRawValue()).toEqual({ reason: 'No show', ban: 'hours', amount: 6 });
    expect(buttonNamed('Give strike').disabled).toBeFalse();

    buttonNamed('Give strike').click();
    http.expectOne('/api/late-league/staff/players/9/strikes').flush(strike(5));
    strikes().flush([]);
    adjustments().flush([]);
    fixture.detectChanges();
    expect(fixture.componentInstance.strikeForm.getRawValue()).toEqual({ reason: '', ban: 'none', amount: 1 });
  });

  it('keeps what was typed for an adjustment the API refuses, and clears it once one is saved', () => {
    pickAlice();
    type('input[type="number"]', '-40');
    type('form:last-of-type textarea', 'Smurf');
    buttonNamed('Adjust MMR').click();
    http.expectOne('/api/late-league/staff/players/9/mmr-adjustments').flush({ status: 500, title: 'Error' }, { status: 500, statusText: 'Server Error' });
    fixture.detectChanges();
    expect(fixture.componentInstance.adjustForm.getRawValue()).toEqual({ change: -40, reason: 'Smurf' });

    buttonNamed('Adjust MMR').click();
    http.expectOne('/api/late-league/staff/players/9/mmr-adjustments').flush({ ...adjustment, change: -40 });
    strikes().flush([]);
    adjustments().flush([]);
    fixture.detectChanges();
    expect(fixture.componentInstance.adjustForm.getRawValue()).toEqual({ change: 0, reason: '' });
  });

  it('lifts a ban in force, and says so', () => {
    pickAlice([strike(1)]);
    buttonNamed('Lift ban').click();
    const lift = http.expectOne('/api/late-league/staff/strikes/1/lift');
    expect(lift.request.method).toBe('POST');
    lift.flush(null, { status: 204, statusText: 'No Content' });
    strikes().flush([strike(1, { liftedAt: '2026-12-02T10:00:00Z', liftedByName: 'Staffer', banInForce: false })]);
    adjustments().flush([]);
    fixture.detectChanges();
    expect(text()).toContain("Alice's ban is lifted.");
    expect(text()).toContain('Lifted by Staffer');
  });

  it('says why a change was refused', () => {
    pickAlice([strike(1)]);
    buttonNamed('Lift ban').click();
    http.expectOne('/api/late-league/staff/strikes/1/lift').flush({ status: 409, title: 'Conflict', detail: 'That strike has no ban in force' }, { status: 409, statusText: 'Conflict' });
    fixture.detectChanges();
    expect(text()).toContain('That strike has no ban in force');
  });

  it('adjusts the MMR with a reason, says before and after, and loads the history again', () => {
    pickAlice();
    expect(buttonNamed('Adjust MMR').disabled).toBeTrue();
    type('input[type="number"]', '-40');
    expect(buttonNamed('Adjust MMR').disabled).toBeTrue();
    const reason = el().querySelectorAll('textarea')[1] as HTMLTextAreaElement;
    reason.value = ' Smurf ';
    reason.dispatchEvent(new Event('input'));
    fixture.detectChanges();
    buttonNamed('Adjust MMR').click();
    const adjust = http.expectOne('/api/late-league/staff/players/9/mmr-adjustments');
    expect(adjust.request.method).toBe('POST');
    expect(adjust.request.body).toEqual({ change: -40, reason: 'Smurf' });
    adjust.flush({ ...adjustment, change: -40, mmrBefore: 1000, mmrAfter: 960 });
    strikes().flush([]);
    adjustments().flush([{ ...adjustment, change: -40, mmrBefore: 1000, mmrAfter: 960 }]);
    fixture.detectChanges();
    expect(text()).toContain("Alice's MMR went from 1000 to 960. Their wins, losses and streaks are unchanged.");
    expect(text()).toContain('1000 → 960');
  });

  it('refuses a change of 0 or past 500, and an adjustment without a reason', () => {
    pickAlice();
    type('input[type="number"]', '501');
    expect(fixture.componentInstance.adjustForm.controls.change.invalid).toBeTrue();
    type('input[type="number"]', 'x');
    expect(fixture.componentInstance.adjustForm.controls.change.value).toBeNull();
    type('input[type="number"]', '0');
    expect(fixture.componentInstance.adjustForm.invalid).toBeTrue();
    el().querySelectorAll('form')[1].dispatchEvent(new Event('submit'));
    http.expectNone('/api/late-league/staff/players/9/mmr-adjustments');
  });

  it('goes back to finding another player', () => {
    pickAlice();
    buttonNamed('Change player').click();
    fixture.detectChanges();
    expect(text()).toContain('Find a player');
    expect(fixture.componentInstance.player()).toBeNull();
  });

  it('ignores the history of a player picked before another', () => {
    fixture.componentInstance.query.set('Ali');
    fixture.detectChanges();
    http.expectOne(r => r.url === '/api/search').flush(found);
    fixture.detectChanges();
    buttonNamed('Alice').click();
    fixture.detectChanges();
    const first = [strikes(), adjustments()];
    buttonNamed('Change player').click();
    first[0].flush([strike(1)]);
    first[1].flush([adjustment]);
    fixture.detectChanges();
    expect(fixture.componentInstance.strikes()).toBeNull();
  });
});

describe('LateLeaguePlayerToolsComponent without a player, with a failing search, or on the server', () => {
  const player = { userID: 9, name: 'Alice', kind: 'Xbox' as const, matchedName: null, pastGamertag: null, years: '2024' };

  const setUp = (providers: object[] = []) => {
    TestBed.configureTestingModule({
      imports: [LateLeaguePlayerToolsComponent],
      providers: [provideHttpClient(), provideHttpClientTesting(), provideRouter([]), ...providers],
    });
    const http = TestBed.inject(HttpTestingController);
    const fixture = TestBed.createComponent(LateLeaguePlayerToolsComponent);
    fixture.detectChanges();
    return { http, fixture, store: fixture.debugElement.injector.get(LateLeaguePlayerToolsStore) };
  };

  it('offers nobody when the search fails', () => {
    const { http, fixture } = setUp();
    fixture.componentInstance.query.set('Ali');
    fixture.detectChanges();
    http.expectOne(r => r.url === '/api/search').flush('no', { status: 500, statusText: 'Server Error' });
    expect(fixture.componentInstance.candidates()).toEqual([]);
    http.verify();
  });

  it('gives, adjusts and loads nothing with no player picked, and lifts a ban saying "the player"', () => {
    const { http, store } = setUp();
    store.give('Late', 'None', null);
    store.adjust(10, 'Fixed');
    store.load();
    http.expectNone(() => true);

    store.lift({ strikeID: 3 } as PlayerStrikeDto);
    http.expectOne('/api/late-league/staff/strikes/3/lift').flush(null, { status: 204, statusText: 'No Content' });
    expect(store.message()).toBe("The player's ban is lifted.");
    http.verify();
  });

  it('looks nothing up on the server, not even for a picked player', () => {
    const { http, fixture, store } = setUp([{ provide: PLATFORM_ID, useValue: 'server' }]);
    fixture.componentInstance.query.set('Ali');
    fixture.detectChanges();
    store.pick(player);
    http.expectNone(() => true);
    expect(store.player()).toBe(player);
    expect(store.strikes()).toBeNull();
    http.verify();
  });
});
