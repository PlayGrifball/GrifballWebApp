import { provideHttpClient, withXhr } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { ApplicationRef } from '@angular/core';
import { TestBed } from '@angular/core/testing';
import { LateLeagueActivityStore } from './lateLeagueActivity.store';

describe('LateLeagueActivityStore', () => {
  let store: LateLeagueActivityStore;
  let http: HttpTestingController;

  beforeEach(() => {
    TestBed.configureTestingModule({ providers: [LateLeagueActivityStore, provideHttpClient(withXhr()), provideHttpClientTesting()] });
    store = TestBed.inject(LateLeagueActivityStore);
    http = TestBed.inject(HttpTestingController);
  });

  afterEach(() => http.verify());

  /** Lets an answered resource take its value (a microtask after the answer). */
  const settle = () => TestBed.inject(ApplicationRef).whenStable();

  it('loads the last sixty nights', async () => {
    TestBed.tick();
    http.expectOne(r => r.url === '/api/late-league/activity' && r.params.get('days') === '60').flush([{ date: '2026-11-20', matches: 3, players: 6 }]);
    await settle();
    expect(store.nights()).toEqual([{ date: '2026-11-20', matches: 3, players: 6 }]);
  });
});
