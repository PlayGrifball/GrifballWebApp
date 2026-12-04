import { provideHttpClient, withXhr } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { ApplicationRef } from '@angular/core';
import { TestBed } from '@angular/core/testing';
import { LiveService, type LiveMessage } from '@core/live/live.service';
import { LIVE_RELOAD_MS } from '@core/live/liveReload';
import { LateLeagueEventsStore } from './lateLeagueEvents.store';

/** The live service as the store sees it: who watches what, and a message to send them. */
class FakeLive {
  readonly watching: { topics: readonly string[], listener: (message: LiveMessage) => void, stopped: boolean }[] = [];

  watch(topics: readonly string[], listener: (message: LiveMessage) => void): () => void {
    const watch = { topics, listener, stopped: false };
    this.watching.push(watch);
    return () => watch.stopped = true;
  }

  send(message: LiveMessage): void {
    for (const watch of this.watching.filter(w => !w.stopped && w.topics.includes(message.topic as string)))
      watch.listener(message);
  }

  get active(): (readonly string[])[] {
    return this.watching.filter(w => !w.stopped).map(w => w.topics);
  }
}

describe('LateLeagueEventsStore', () => {
  let store: LateLeagueEventsStore;
  let http: HttpTestingController;
  let live: FakeLive;
  const none = { current: [], upcoming: [], past: [] };

  beforeEach(() => {
    live = new FakeLive();
    TestBed.configureTestingModule({
      providers: [LateLeagueEventsStore, provideHttpClient(withXhr()), provideHttpClientTesting(), { provide: LiveService, useValue: live }],
    });
    store = TestBed.inject(LateLeagueEventsStore);
    http = TestBed.inject(HttpTestingController);
  });

  afterEach(() => http.verify());

  const settle = () => TestBed.inject(ApplicationRef).whenStable();

  it('loads the events, and is loading until they arrive', async () => {
    TestBed.tick();
    expect(store.firstLoad()).toBeTrue();
    expect(store.events()).toBeNull();

    http.expectOne('/api/late-league/events').flush({ ...none, current: [{ lateLeagueEventID: 1 }] });
    await settle();

    expect(store.firstLoad()).toBeFalse();
    expect(store.failed()).toBeFalse();
    expect(store.events()!.current).toHaveSize(1);
  });

  it('says when they could not be loaded', async () => {
    TestBed.tick();
    http.expectOne('/api/late-league/events').flush('x', { status: 500, statusText: 'Server Error' });
    await settle();

    expect(store.failed()).toBeTrue();
    expect(store.events()).toBeNull();
  });

  it('watches the events and loads them again, in place, when one changes', async () => {
    TestBed.tick();
    http.expectOne('/api/late-league/events').flush(none);
    await settle();
    expect(live.active).toEqual([['lateleagueevents']]);

    jasmine.clock().install();
    try {
      spyOn(Math, 'random').and.returnValue(0);
      live.send({ topic: 'lateleagueevents' });
      jasmine.clock().tick(LIVE_RELOAD_MS);
    } finally {
      jasmine.clock().uninstall();
    }
    TestBed.tick();
    http.expectOne('/api/late-league/events').flush({ ...none, past: [{ lateLeagueEventID: 2 }] });
    await settle();

    expect(store.events()!.past).toHaveSize(1);
  });
});
