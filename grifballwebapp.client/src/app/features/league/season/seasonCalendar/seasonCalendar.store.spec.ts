import { provideHttpClient, withXhr } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { ApplicationRef, signal } from '@angular/core';
import { TestBed } from '@angular/core/testing';
import type { CalendarMatchDto, SeasonCalendarDto, SeasonLiveDto } from '@api/models';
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

  const calendarOf = (...ids: number[]): SeasonCalendarDto => ({ dates: null, matches: ids.map(seasonMatchID => ({ seasonMatchID }) as CalendarMatchDto) });
  const shown = () => store.matches().map(m => m.seasonMatchID);

  /** Season 4's calendar shown, with match 1 on it. */
  async function load(): Promise<void> {
    store.seasonID.use(signal(4));
    TestBed.tick();
    expect(store.firstLoad()).toBeTrue();
    http.expectOne(url).flush(calendarOf(1));
    await settle();
    expect(shown()).toEqual([1]);
  }

  /** The calendar read again, on a change that comes without its data. */
  function readAgain() {
    jasmine.clock().install();
    try {
      // No spread: a reload runs LIVE_RELOAD_MS after a change
      spyOn(Math, 'random').and.returnValue(0);
      watched[0].listener({ topic: 'season:4' });
      jasmine.clock().tick(LIVE_RELOAD_MS);
    } finally {
      jasmine.clock().uninstall();
    }
    TestBed.tick();
    return http.expectOne(url);
  }

  it("takes the calendar pushed with a change to the season, with no request, and not another season's", async () => {
    await load();
    expect(watched.map(w => w.topics)).toEqual([['season:4']]);
    const push = (seasonID: number, calendar: SeasonCalendarDto) =>
      watched[0].listener({ topic: 'season:4', data: { seasonID, calendar } as SeasonLiveDto });
    push(4, calendarOf(2));
    expect(shown()).toEqual([2]);
    push(5, calendarOf(3));
    expect(shown()).toEqual([2]);
  });

  it('keeps the last calendar while it is read again, and when that fails', async () => {
    await load();
    const again = readAgain();
    expect(shown()).toEqual([1]);
    expect(store.firstLoad()).toBeFalse();
    again.flush(null, { status: 502, statusText: 'Bad Gateway' });
    await settle();
    expect(shown()).toEqual([1]);
    expect(store.failing()).toBeFalse();
  });

  it("reads it again after the viewer's own change, keeping the last one meanwhile", async () => {
    const changes = signal(0);
    store.changes.use(changes);
    await load();
    changes.set(1);
    TestBed.tick();
    expect(store.firstLoad()).toBeFalse();
    expect(shown()).toEqual([1]);
    http.expectOne(url).flush(calendarOf(1, 2));
    await settle();
    expect(shown()).toEqual([1, 2]);
  });

  it("shows nothing of the previous season's while another loads", async () => {
    const seasonID = signal(4);
    store.seasonID.use(seasonID);
    TestBed.tick();
    http.expectOne(url).flush(calendarOf(1));
    await settle();
    expect(shown()).toEqual([1]);
    seasonID.set(5);
    TestBed.tick();
    expect(shown()).toEqual([]);
    expect(store.firstLoad()).toBeTrue();
    http.expectOne('/api/seasons/5/matches/calendar').flush(calendarOf(9));
    await settle();
    expect(shown()).toEqual([9]);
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
