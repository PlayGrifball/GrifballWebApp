import { HttpErrorResponse } from '@angular/common/http';
import { TestBed } from '@angular/core/testing';
import type { QuickSearchPlayerDto, SignupBodyDto, SignupResponseDto } from '@api/models';
import { LeaderboardsService } from '@api/services/leaderboards.service';
import { SignupsService } from '@api/services/signups.service';
import { of, Subject, throwError } from 'rxjs';
import { AvailabilityService } from '../../availability.service';
import { PLAYER_SEARCH_DEBOUNCE_MS, StaffSignupStore } from './staffSignup.store';

describe('StaffSignupStore', () => {
  let store: StaffSignupStore;
  let api: jasmine.SpyObj<SignupsService>;
  let leaderboards: jasmine.SpyObj<LeaderboardsService>;

  const timeslots = [{ optionID: 1, dayOfWeek: 'Monday', time: '19:00:00', isChecked: true, noLongerOffered: null } as const];
  const response = (overrides: Partial<SignupResponseDto> = {}): SignupResponseDto => ({
    seasonID: 3, userID: 7, personName: 'Ana', timestamp: '2026-01-07T19:00:00Z', teamName: 'Reds', willCaptain: true,
    requiresAssistanceDrafting: false, region: null, timeslots: [...timeslots], ...overrides,
  });
  const body: SignupBodyDto = { teamName: 'Reds', willCaptain: true, requiresAssistanceDrafting: false, timeslots: [...timeslots] };

  beforeEach(() => {
    api = jasmine.createSpyObj<SignupsService>('SignupsService', ['getSignupForStaff', 'addSignupByStaff', 'changeSignupByStaff']);
    leaderboards = jasmine.createSpyObj<LeaderboardsService>('LeaderboardsService', ['searchPlayers']);
    TestBed.configureTestingModule({
      providers: [
        StaffSignupStore,
        { provide: SignupsService, useValue: api },
        { provide: LeaderboardsService, useValue: leaderboards },
        { provide: AvailabilityService, useValue: { getDif: () => 60 } },
      ],
    });
    store = TestBed.inject(StaffSignupStore);
  });

  it("loads the player's signup, with the times in the viewer's zone", () => {
    api.getSignupForStaff.and.returnValue(of(response()));

    store.load(3, 7, 'Searched');

    expect(api.getSignupForStaff).toHaveBeenCalledOnceWith({ seasonID: 3, userID: 7, offset: 60 });
    expect(store.player()).toEqual({ userID: 7, name: 'Ana' });
    expect(store.signup()).toEqual(body);
    expect(store.loaded()).toBeTrue();
  });

  it('says why a player cannot be loaded, and goes back to picking one', () => {
    api.getSignupForStaff.and.returnValue(throwError(() => new HttpErrorResponse({ status: 404, error: { detail: 'There is no such player with a gamertag.' } })));

    store.load(3, 7, 'Nobody');

    expect(store.error()).toBe('There is no such player with a gamertag.');
    expect(store.picked()).toBeFalse();
  });

  it('adds the signup, or corrects it, and is done once the server takes it', () => {
    api.getSignupForStaff.and.returnValue(of(response()));
    api.addSignupByStaff.and.returnValue(of({ playerNotice: '' }));
    api.changeSignupByStaff.and.returnValue(of({ playerNotice: '' }));
    store.load(3, 7, 'Ana');
    const done = jasmine.createSpy('done');

    store.save(3, true, body, done);
    store.save(3, false, body, done);

    expect(api.addSignupByStaff).toHaveBeenCalledOnceWith({ seasonID: 3, userID: 7, body });
    expect(api.changeSignupByStaff).toHaveBeenCalledOnceWith({ seasonID: 3, userID: 7, body });
    expect(done).toHaveBeenCalledTimes(2);
    expect(store.saving()).toBeFalse();
  });

  it('keeps the reason a signup was refused, and is not done', () => {
    api.getSignupForStaff.and.returnValue(of(response()));
    api.addSignupByStaff.and.returnValue(throwError(() => new HttpErrorResponse({ status: 409, error: { detail: 'That player is already signed up for this season.' } })));
    store.load(3, 7, 'Ana');
    const done = jasmine.createSpy('done');

    store.save(3, true, body, done);

    expect(store.error()).toBe('That player is already signed up for this season.');
    expect(store.saving()).toBeFalse();
    expect(done).not.toHaveBeenCalled();
  });

  it('saves nothing before a player is picked', () => {
    store.save(3, true, body, () => {});

    expect(api.addSignupByStaff).not.toHaveBeenCalled();
  });

  it('forgets the player to pick another', () => {
    api.getSignupForStaff.and.returnValue(of(response()));
    store.load(3, 7, 'Ana');

    store.unpick();

    expect(store.picked()).toBeFalse();
  });

  it('searches the players once typing pauses, and nothing for too little text', () => {
    jasmine.clock().install();
    try {
    const found = [{ userID: 7, name: 'Ana' } as QuickSearchPlayerDto];
    leaderboards.searchPlayers.and.returnValue(of(found));

    store.search('a');
    jasmine.clock().tick(PLAYER_SEARCH_DEBOUNCE_MS);
    expect(leaderboards.searchPlayers).not.toHaveBeenCalled();

    store.search('an');
    jasmine.clock().tick(PLAYER_SEARCH_DEBOUNCE_MS - 1);
    expect(leaderboards.searchPlayers).not.toHaveBeenCalled();
    jasmine.clock().tick(1);

    expect(leaderboards.searchPlayers).toHaveBeenCalledOnceWith({ query: 'an' });
    expect(store.results()).toEqual(found);
    } finally {
      jasmine.clock().uninstall();
    }
  });

  it('keeps the name it was given when the answer has none, and takes an answer without times as having none', () => {
    api.getSignupForStaff.and.returnValue(of(response({ personName: null, timeslots: undefined as unknown as SignupResponseDto['timeslots'] })));

    store.load(3, 7, 'Searched');

    expect(store.player()).toEqual({ userID: 7, name: 'Searched' });
    expect(store.signup().timeslots).toEqual([]);
  });

  it('finds nobody when the search fails', () => {
    leaderboards.searchPlayers.and.returnValue(throwError(() => new HttpErrorResponse({ status: 500 })));
    jasmine.clock().install();
    try {
      store.search('an');
      jasmine.clock().tick(PLAYER_SEARCH_DEBOUNCE_MS);
      expect(store.results()).toEqual([]);
    } finally {
      jasmine.clock().uninstall();
    }
  });

  it('keeps the player last picked when an earlier pick answers late', () => {
    const ana = new Subject<SignupResponseDto>();
    const ben = new Subject<SignupResponseDto>();
    api.getSignupForStaff.and.callFake(p => p.userID === 7 ? ana : ben);

    store.load(3, 7, 'Ana');
    store.unpick();
    store.load(3, 8, 'Ben');
    ben.next(response({ userID: 8, personName: 'Ben', teamName: 'Blues' }));
    ana.next(response());

    expect(store.player()).toEqual({ userID: 8, name: 'Ben' });
    expect(store.signup().teamName).toBe('Blues');
    expect(ana.observed).toBeFalse();
  });

  it('forgets a pick that is dropped before it answers', () => {
    const ana = new Subject<SignupResponseDto>();
    api.getSignupForStaff.and.returnValue(ana);

    store.load(3, 7, 'Ana');
    store.unpick();
    ana.next(response());

    expect(store.picked()).toBeFalse();
  });

  it('keeps the player, with the reason and a way to try again, when correcting a signup fails to load', () => {
    api.getSignupForStaff.and.returnValue(throwError(() => new HttpErrorResponse({ status: 500 })));

    store.load(3, 7, 'Ana', false);

    expect(store.player()).toEqual({ userID: 7, name: 'Ana' });
    expect(store.error()).toBe("The player's signup could not be loaded.");
    expect(store.loadFailed()).toBeTrue();
  });
});
