import { provideHttpClient, withXhr } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { ApplicationRef, signal } from '@angular/core';
import { TestBed } from '@angular/core/testing';
import type { SaveLateLeagueEventRequest } from '@api/models';
import { LateLeagueEventFormStore } from './lateLeagueEventForm.store';

describe('LateLeagueEventFormStore', () => {
  let store: LateLeagueEventFormStore;
  let http: HttpTestingController;
  const request: SaveLateLeagueEventRequest = {
    name: 'Winter wins', description: null, startsAt: '2026-12-01T00:00:00Z', endsAt: '2026-12-08T00:00:00Z', metric: 'Wins', minGames: 3, medalID: null,
  };

  beforeEach(() => {
    TestBed.configureTestingModule({ providers: [LateLeagueEventFormStore, provideHttpClient(withXhr()), provideHttpClientTesting()] });
    store = TestBed.inject(LateLeagueEventFormStore);
    http = TestBed.inject(HttpTestingController);
  });

  afterEach(() => http.verify());

  const settle = () => TestBed.inject(ApplicationRef).whenStable();

  describe('a new event', () => {
    beforeEach(() => store.lateLeagueEventID.use(signal(undefined)));

    it('loads no event, and lists the medals to pick from', async () => {
      TestBed.tick();
      http.expectNone('/api/late-league/events/undefined');
      http.expectOne('/api/late-league/events/medals').flush([{ medalID: 7, medalName: 'Killing Spree' }]);
      await settle();

      expect(store.event()).toBeNull();
      expect(store.medals()).toEqual([{ medalID: 7, medalName: 'Killing Spree' }]);
      expect(store.medalsFailed()).toBeFalse();
    });

    it('makes the event, busy meanwhile, and hands it over', () => {
      const done = jasmine.createSpy('done');

      store.save(request, done);
      expect(store.busy()).toBeTrue();
      const made = http.expectOne({ method: 'POST', url: '/api/late-league/events' });
      expect(made.request.body).toEqual(request);
      made.flush({ lateLeagueEventID: 9 });

      expect(done).toHaveBeenCalledWith({ lateLeagueEventID: 9 } as never);
      expect(store.busy()).toBeFalse();
    });

    it('says why a save was refused', () => {
      const done = jasmine.createSpy('done');

      store.save(request, done);
      http.expectOne('/api/late-league/events').flush({ detail: 'An event needs a name.' }, { status: 400, statusText: 'Bad Request' });

      expect(done).not.toHaveBeenCalled();
      expect(store.busy()).toBeFalse();
      expect(store.error()).toBe('An event needs a name.');
    });

    it('says when the medals could not be loaded', async () => {
      TestBed.tick();
      http.expectOne('/api/late-league/events/medals').flush('x', { status: 500, statusText: 'Server Error' });
      await settle();

      expect(store.medalsFailed()).toBeTrue();
      expect(store.medals()).toEqual([]);
    });
  });

  describe('an event being changed', () => {
    beforeEach(() => store.lateLeagueEventID.use(signal(4)));

    it('loads it', async () => {
      TestBed.tick();
      http.expectOne('/api/late-league/events/medals').flush([]);
      http.expectOne('/api/late-league/events/4').flush({ event: { lateLeagueEventID: 4, name: 'Winter wins' }, standings: [] });
      await settle();

      expect(store.event()!.name).toBe('Winter wins');
      expect(store.missing()).toBeFalse();
      expect(store.failed()).toBeFalse();
    });

    it('knows an event there is none of', async () => {
      TestBed.tick();
      http.expectOne('/api/late-league/events/medals').flush([]);
      http.expectOne('/api/late-league/events/4').flush({ title: 'Not found' }, { status: 404, statusText: 'Not Found' });
      await settle();
      expect(store.missing()).toBeTrue();
      expect(store.failed()).toBeFalse();
    });

    it('saves to that event', () => {
      const done = jasmine.createSpy('done');

      store.save(request, done);
      http.expectOne({ method: 'POST', url: '/api/late-league/events/4' }).flush({ lateLeagueEventID: 4 });

      expect(done).toHaveBeenCalled();
    });
  });
});
