import { provideHttpClient, withXhr } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { ApplicationRef, signal } from '@angular/core';
import { TestBed } from '@angular/core/testing';
import type { CalendarMatchDto } from '@api/models';
import { LiveService, type LiveMessage } from '@core/live/live.service';
import { LIVE_RELOAD_MS } from '@core/live/liveReload';
import { SeasonCalendarStore } from './seasonCalendar.store';

describe('SeasonCalendarStore', () => {
  let store: SeasonCalendarStore;
  let http: HttpTestingController;
  let watched: { topics: readonly string[], listener: (message: LiveMessage) => void }[];

  beforeEach(() => {
    watched = [];
    const live = {
      watch: (topics: readonly string[], listener: (message: LiveMessage) => void) => {
        watched.push({ topics, listener });
        return () => undefined;
      },
    };
    TestBed.configureTestingModule({
      providers: [SeasonCalendarStore, provideHttpClient(withXhr()), provideHttpClientTesting(), { provide: LiveService, useValue: live }],
    });
    store = TestBed.inject(SeasonCalendarStore);
    http = TestBed.inject(HttpTestingController);
  });
  afterEach(() => http.verify());

  const settle = () => TestBed.inject(ApplicationRef).whenStable();
  const url = '/api/seasons/4/matches/calendar';

  it('asks for nothing without a season', () => {
    store.seasonID.use(signal(0));
    TestBed.tick();
    http.expectNone(() => true);
    expect(store.matches()).toEqual([]);
    expect(store.dates()).toBeNull();
    expect(watched).toEqual([]);
  });

  it('reads the calendar again when the season or its bracket changes, keeping the last one meanwhile', async () => {
    store.seasonID.use(signal(4));
    TestBed.tick();
    expect(store.firstLoad()).toBeTrue();
    http.expectOne(url).flush({ dates: null, matches: [{ seasonMatchID: 1 } as CalendarMatchDto] });
    await settle();
    expect(store.matches().map(m => m.seasonMatchID)).toEqual([1]);
    expect(watched.map(w => w.topics)).toEqual([['season:4', 'bracket:4']]);

    jasmine.clock().install();
    try {
      // No spread: a reload runs LIVE_RELOAD_MS after a change
      spyOn(Math, 'random').and.returnValue(0);
      watched[0].listener({ topic: 'bracket:4' });
      jasmine.clock().tick(LIVE_RELOAD_MS);
    } finally {
      jasmine.clock().uninstall();
    }
    TestBed.tick();
    expect(store.matches()).toHaveSize(1);
    http.expectOne(url).flush({ dates: null, matches: [] });
    await settle();
    expect(store.matches()).toEqual([]);
  });

  it('says when it could not be read', async () => {
    store.seasonID.use(signal(4));
    TestBed.tick();
    http.expectOne(url).flush(null, { status: 500, statusText: 'Server Error' });
    await settle();
    expect(store.failing()).toBeTrue();
    expect(store.matches()).toEqual([]);
  });
});
