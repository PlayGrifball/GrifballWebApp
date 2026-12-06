import { provideHttpClient, withXhr } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { ApplicationRef, signal } from '@angular/core';
import { TestBed } from '@angular/core/testing';
import { ByGameChartStore } from './byGameChart.store';

describe('ByGameChartStore', () => {
  let store: ByGameChartStore;
  let http: HttpTestingController;

  beforeEach(() => {
    TestBed.configureTestingModule({ providers: [ByGameChartStore, provideHttpClient(withXhr()), provideHttpClientTesting()] });
    store = TestBed.inject(ByGameChartStore);
    http = TestBed.inject(HttpTestingController);
  });

  afterEach(() => http.verify());

  /** Lets an answered resource take its value (a microtask after the answer). */
  const settle = () => TestBed.inject(ApplicationRef).whenStable();

  it('asks for the formats chosen, none named for every format', async () => {
    const formats = signal<('LeagueSeason' | 'Tournament' | 'LateLeague')[]>([]);
    store.formats.use(formats);
    TestBed.tick();
    http.expectOne(r => r.url === '/api/leaderboards/charts' && !r.params.has('formats')).flush({ league: null, leagueByGame: [], leaders: [] });
    await settle();
    expect(store.data()!.leaders).toEqual([]);

    formats.set(['LateLeague']);
    TestBed.tick();
    http.expectOne(r => r.url === '/api/leaderboards/charts' && r.params.getAll('formats')?.join() === 'LateLeague').flush({ league: null, leagueByGame: [], leaders: [] });
  });
});
