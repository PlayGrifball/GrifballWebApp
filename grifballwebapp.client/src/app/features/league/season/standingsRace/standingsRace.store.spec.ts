import { provideHttpClient, withXhr } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { ApplicationRef, signal } from '@angular/core';
import { TestBed } from '@angular/core/testing';
import { StandingsRaceStore } from './standingsRace.store';

describe('StandingsRaceStore', () => {
  let store: StandingsRaceStore;
  let http: HttpTestingController;

  beforeEach(() => {
    TestBed.configureTestingModule({ providers: [StandingsRaceStore, provideHttpClient(withXhr()), provideHttpClientTesting()] });
    store = TestBed.inject(StandingsRaceStore);
    http = TestBed.inject(HttpTestingController);
  });

  afterEach(() => http.verify());

  /** Lets an answered resource take its value (a microtask after the answer). */
  const settle = () => TestBed.inject(ApplicationRef).whenStable();

  it('asks for nothing without a season, then for the season\'s race', async () => {
    const seasonID = signal(0);
    store.seasonID.use(seasonID);
    TestBed.tick();
    http.expectNone(() => true);
    seasonID.set(4);
    TestBed.tick();
    http.expectOne('/api/seasons/4/standings/race').flush({ weeks: [1], teams: [] });
    await settle();
    expect(store.data()).toEqual({ weeks: [1], teams: [] });
  });
});
