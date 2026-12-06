import { provideHttpClient, withXhr } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { ApplicationRef, signal } from '@angular/core';
import { TestBed } from '@angular/core/testing';
import { ActivityCalendarStore } from './activityCalendar.store';

describe('ActivityCalendarStore', () => {
  let store: ActivityCalendarStore;
  let http: HttpTestingController;

  beforeEach(() => {
    TestBed.configureTestingModule({ providers: [ActivityCalendarStore, provideHttpClient(withXhr()), provideHttpClientTesting()] });
    store = TestBed.inject(ActivityCalendarStore);
    http = TestBed.inject(HttpTestingController);
  });

  afterEach(() => http.verify());

  /** Lets an answered resource take its value (a microtask after the answer). */
  const settle = () => TestBed.inject(ApplicationRef).whenStable();

  it('asks for nothing until it has the player, then the nights they played on', async () => {
    TestBed.tick();
    http.expectNone(() => true);
    store.userID.use(signal(7));
    TestBed.tick();
    http.expectOne('/api/users/7/activity').flush([{ date: '2026-01-02', games: 3 }]);
    await settle();
    expect(store.days()).toEqual([{ date: '2026-01-02', games: 3 }]);
  });

  it('has none for no such player', async () => {
    store.userID.use(signal(9));
    TestBed.tick();
    http.expectOne('/api/users/9/activity').flush(null, { status: 404, statusText: 'Not Found' });
    await settle();
    expect(store.days()).toBeNull();
  });
});
