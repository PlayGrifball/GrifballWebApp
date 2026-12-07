import { provideHttpClient, withXhr } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { ApplicationRef, signal } from '@angular/core';
import { TestBed } from '@angular/core/testing';
import { MmrHistoryStore } from './mmrHistory.store';

describe('MmrHistoryStore', () => {
  let store: MmrHistoryStore;
  let http: HttpTestingController;

  beforeEach(() => {
    TestBed.configureTestingModule({ providers: [MmrHistoryStore, provideHttpClient(withXhr()), provideHttpClientTesting()] });
    store = TestBed.inject(MmrHistoryStore);
    http = TestBed.inject(HttpTestingController);
  });

  afterEach(() => http.verify());

  /** Lets an answered resource take its value (a microtask after the answer). */
  const settle = () => TestBed.inject(ApplicationRef).whenStable();

  it('asks for nothing until it has the player, then their history, and none for no such player', async () => {
    TestBed.tick();
    http.expectNone(() => true);
    const userID = signal(7);
    store.userID.use(userID);
    TestBed.tick();
    http.expectOne('/api/users/7/mmr-history').flush({ start: 1000, current: 1000, points: [] });
    await settle();
    expect(store.data()!.start).toBe(1000);

    userID.set(8);
    TestBed.tick();
    http.expectOne('/api/users/8/mmr-history').flush(null, { status: 404, statusText: 'Not Found' });
    await settle();
    expect(store.data()).toBeNull();
  });
});
