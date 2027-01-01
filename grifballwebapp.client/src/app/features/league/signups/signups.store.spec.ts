import { HttpErrorResponse } from '@angular/common/http';
import { ApplicationRef, signal } from '@angular/core';
import { TestBed } from '@angular/core/testing';
import type { SeasonSummaryDto, SignupResponseDto, SeasonSignupTimesDto } from '@api/models';
import { SeasonService } from '@api/services/season.service';
import { SeasonHistoryService } from '@api/services/season-history.service';
import { SignupsService } from '@api/services/signups.service';
import { of, Subject, throwError } from 'rxjs';
import { SeasonSummaryService } from '../season/seasonSummary';
import { SignupsStore } from './signups.store';

const signup = (personName: string) => ({ personName }) as SignupResponseDto;
const summary = { signupCount: 1 } as SeasonSummaryDto;

describe('SignupsStore', () => {
  let store: SignupsStore;
  let seasons: jasmine.SpyObj<SeasonService>;
  let history: jasmine.SpyObj<SeasonHistoryService>;
  let api: jasmine.SpyObj<SignupsService>;

  beforeEach(() => {
    api = jasmine.createSpyObj<SignupsService>('SignupsService', ['getSignups', 'withdrawSignupByStaff', 'getWithdrawals', 'allowSignupByStaff']);
    api.getWithdrawals.and.returnValue(of([]));
    seasons = jasmine.createSpyObj<SeasonService>('SeasonService', ['getCurrentSeasonId']);
    history = jasmine.createSpyObj<SeasonHistoryService>('SeasonHistoryService', ['getPreviousSignups']);
    history.getPreviousSignups.and.returnValue(of(null as unknown as SeasonSignupTimesDto));
    api.getSignups.and.callFake(p => of([signup(`Season ${p.seasonID}`)]));
    seasons.getCurrentSeasonId.and.returnValue(of(9));
    TestBed.configureTestingModule({
      providers: [
        SignupsStore,
        { provide: SignupsService, useValue: api },
        { provide: SeasonService, useValue: seasons },
        { provide: SeasonHistoryService, useValue: history },
        { provide: SeasonSummaryService, useValue: { get: () => of(summary) } },
      ],
    });
    store = TestBed.inject(SignupsStore);
  });

  const settle = () => TestBed.inject(ApplicationRef).whenStable();

  it('asks for nothing until it has the season', () => {
    TestBed.tick();
    expect(api.getSignups).not.toHaveBeenCalled();
    expect(seasons.getCurrentSeasonId).not.toHaveBeenCalled();
    expect(store.firstLoad()).toBeFalse();
  });

  it("loads the route's season's signups and summary", async () => {
    store.seasonID.use(signal(3));
    await settle();
    expect(store.shownSeasonID()).toBe(3);
    expect(store.signUps().map(s => s.personName)).toEqual(['Season 3']);
    expect(store.summary()).toEqual(summary);
    expect(store.firstLoad()).toBeFalse();
    expect(seasons.getCurrentSeasonId).not.toHaveBeenCalled();
  });

  it('shows the current season when the route names none, waiting (a skeleton) until it knows which', async () => {
    const current = new Subject<number>();
    seasons.getCurrentSeasonId.and.returnValue(current);
    store.seasonID.use(signal(0));
    TestBed.tick();
    expect(store.firstLoad()).toBeTrue();
    expect(api.getSignups).not.toHaveBeenCalled();
    current.next(9);
    current.complete();
    await settle();
    expect(store.shownSeasonID()).toBe(9);
    expect(store.signUps().map(s => s.personName)).toEqual(['Season 9']);
    expect(store.firstLoad()).toBeFalse();
  });

  it("drops the last season's signups for a new one, canceling their request", async () => {
    const late = new Subject<SignupResponseDto[]>();
    api.getSignups.and.callFake(p => p.seasonID === 3 ? late : of([signup('Simmons')]));
    const seasonID = signal(3);
    store.seasonID.use(seasonID);
    TestBed.tick();
    expect(late.observed).toBeTrue();

    seasonID.set(4);
    TestBed.tick();
    expect(late.observed).toBeFalse();
    await settle();
    expect(store.signUps().map(s => s.personName)).toEqual(['Simmons']);
  });

  it('fails, with no signups, when they cannot be read, and logs it', async () => {
    spyOn(console, 'error');
    api.getSignups.and.returnValue(throwError(() => new Error('down')));
    store.seasonID.use(signal(3));
    await settle();
    expect(store.signUps()).toEqual([]);
    expect(store.failed()).toBeTrue();
    expect(store.firstLoad()).toBeFalse();
    expect(console.error).toHaveBeenCalled();
  });

  it('withdraws a signup for staff, and reads the list again', async () => {
    api.withdrawSignupByStaff.and.returnValue(of({ playerNotice: 'They were sent a Discord message.' }));
    store.seasonID.use(signal(3));
    await settle();
    const before = api.getSignups.calls.count();

    store.withdraw(7, false, 'Left the league');
    await settle();

    expect(api.withdrawSignupByStaff).toHaveBeenCalledOnceWith({ seasonID: 3, userID: 7, body: { canSignUpAgain: false, reason: 'Left the league' } });
    expect(api.getSignups.calls.count()).toBeGreaterThan(before);
    expect(store.withdrawError()).toBeNull();
  });

  it('keeps the reason a withdrawal was refused, and the list as it was', async () => {
    spyOn(console, 'error');
    api.withdrawSignupByStaff.and.returnValue(throwError(() => new HttpErrorResponse({ status: 409, error: { detail: 'Take them off the roster first.' } })));
    store.seasonID.use(signal(3));
    await settle();
    const before = api.getSignups.calls.count();

    store.withdraw(7, false, 'Left the league');

    expect(store.withdrawError()).toBe('Take them off the roster first.');
    expect(api.getSignups.calls.count()).toBe(before);
  });

  it('reads the list again when asked, after staff added or corrected a signup', async () => {
    store.seasonID.use(signal(3));
    await settle();
    const before = api.getSignups.calls.count();

    store.reload();
    await settle();

    expect(api.getSignups.calls.count()).toBe(before + 1);
  });

  it("drops a withdrawal's refusal when the page moves to another season", async () => {
    spyOn(console, 'error');
    api.withdrawSignupByStaff.and.returnValue(throwError(() => new HttpErrorResponse({ status: 409, error: { detail: 'Take them off the roster first.' } })));
    const season = signal(3);
    store.seasonID.use(season);
    await settle();
    store.withdraw(7, false, 'Left the league');
    expect(store.withdrawError()).toBe('Take them off the roster first.');

    season.set(4);
    await settle();

    expect(store.withdrawError()).toBeNull();
  });

  it('can drop the refusal, as when staff open a form to put it right', () => {
    spyOn(console, 'error');
    api.withdrawSignupByStaff.and.returnValue(throwError(() => new HttpErrorResponse({ status: 409, error: { detail: 'Take them off the roster first.' } })));
    store.seasonID.use(signal(3));
    store.withdraw(7, false, 'Left the league');

    store.clearWithdrawError();

    expect(store.withdrawError()).toBeNull();
  });

  it('keeps the notice a withdrawal gave staff, until the season changes', async () => {
    api.withdrawSignupByStaff.and.returnValue(of({ playerNotice: 'They were sent a Discord message.' }));
    const season = signal(3);
    store.seasonID.use(season);
    await settle();

    store.withdraw(7, true, null);
    const shown = store.notice();
    season.set(4);
    await settle();

    expect([shown, store.notice()]).toEqual(['They were sent a Discord message.', '']);
  });

  it('reads who cannot sign up again only for staff, and lifting it reads the list again', async () => {
    const lifted = [{ userID: 8, personName: 'Bo', timestamp: '2026-01-08T19:00:00Z', reason: null }];
    api.getWithdrawals.and.returnValues(of(lifted), of([]));
    api.allowSignupByStaff.and.returnValue(of({ playerNotice: '' }));
    store.seasonID.use(signal(3));
    await settle();
    expect(api.getWithdrawals).not.toHaveBeenCalled();

    store.forStaff.use(signal(true));
    await settle();
    expect(store.withdrawals()).toEqual(lifted);
    store.allow(8);
    await settle();

    expect(api.allowSignupByStaff).toHaveBeenCalledOnceWith({ seasonID: 3, userID: 8 });
    expect(store.withdrawals()).toEqual([]);
  });
  it('keeps the reason lifting a withdrawal was refused', async () => {
    spyOn(console, 'error');
    api.allowSignupByStaff.and.returnValue(throwError(() => new HttpErrorResponse({ status: 404, error: { detail: 'They are not barred.' } })));
    store.seasonID.use(signal(3));
    await settle();

    store.allow(8);

    expect(store.withdrawError()).toBe('They are not barred.');
  });

  it('logs, and lists no one, when who cannot sign up again cannot be read', async () => {
    spyOn(console, 'error');
    api.getWithdrawals.and.returnValue(throwError(() => new Error('down')));
    store.seasonID.use(signal(3));
    store.forStaff.use(signal(true));
    await settle();

    expect(store.withdrawals()).toEqual([]);
    expect(console.error).toHaveBeenCalled();
  });
});
