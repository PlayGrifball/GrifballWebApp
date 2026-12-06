import { provideHttpClient, withXhr } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { ApplicationRef } from '@angular/core';
import { TestBed } from '@angular/core/testing';
import { PlayStyleStore } from './playStyle.store';

describe('PlayStyleStore', () => {
  let store: PlayStyleStore;
  let http: HttpTestingController;

  beforeEach(() => {
    TestBed.configureTestingModule({ providers: [PlayStyleStore, provideHttpClient(withXhr()), provideHttpClientTesting()] });
    store = TestBed.inject(PlayStyleStore);
    http = TestBed.inject(HttpTestingController);
  });

  afterEach(() => http.verify());

  /** Lets an answered resource take its value (a microtask after the answer). */
  const settle = () => TestBed.inject(ApplicationRef).whenStable();

  it('loads the league\'s totals', async () => {
    TestBed.tick();
    http.expectOne('/api/leaderboards/charts').flush({ league: null, leagueByGame: [], leaders: [] });
    await settle();
    expect(store.league()).toEqual({ league: null, leagueByGame: [], leaders: [] });
  });

  it('has nothing when the totals fail to load', async () => {
    TestBed.tick();
    http.expectOne('/api/leaderboards/charts').flush('boom', { status: 500, statusText: 'Server Error' });
    await settle();
    expect(store.league()).toBeNull();
  });
});
