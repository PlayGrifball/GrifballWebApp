import { provideHttpClient, withXhr } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { ApplicationRef, signal } from '@angular/core';
import { TestBed } from '@angular/core/testing';
import { LiveService, type LiveMessage } from '@core/live/live.service';
import { LIVE_RELOAD_MS } from '@core/live/liveReload';
import { LateLeagueEventStore } from './lateLeagueEvent.store';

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
}

describe('LateLeagueEventStore', () => {
  let store: LateLeagueEventStore;
  let http: HttpTestingController;
  let live: FakeLive;
  const detail = { event: { lateLeagueEventID: 4, name: 'Winter wins' }, standings: [] };

  beforeEach(() => {
    live = new FakeLive();
    TestBed.configureTestingModule({
      providers: [LateLeagueEventStore, provideHttpClient(withXhr()), provideHttpClientTesting(), { provide: LiveService, useValue: live }],
    });
    store = TestBed.inject(LateLeagueEventStore);
    store.lateLeagueEventID.use(signal(4));
    http = TestBed.inject(HttpTestingController);
  });

  afterEach(() => http.verify());

  const settle = () => TestBed.inject(ApplicationRef).whenStable();

  it('loads the event with its standings', async () => {
    TestBed.tick();
    expect(store.firstLoad()).toBeTrue();

    http.expectOne('/api/late-league/events/4').flush(detail);
    await settle();

    expect(store.detail()).toEqual(detail as never);
    expect(store.missing()).toBeFalse();
    expect(store.failed()).toBeFalse();
  });

  it('knows an event there is none of', async () => {
    TestBed.tick();
    http.expectOne('/api/late-league/events/4').flush({ title: 'Not found' }, { status: 404, statusText: 'Not Found' });
    await settle();

    expect(store.missing()).toBeTrue();
    expect(store.detail()).toBeNull();
    expect(store.failed()).toBeFalse();
  });

  it('says when it could not be loaded', async () => {
    TestBed.tick();
    http.expectOne('/api/late-league/events/4').flush('x', { status: 500, statusText: 'Server Error' });
    await settle();

    expect(store.failed()).toBeTrue();
    expect(store.missing()).toBeFalse();
  });

  it('loads it again, in place, when the events change', async () => {
    TestBed.tick();
    http.expectOne('/api/late-league/events/4').flush(detail);
    await settle();

    jasmine.clock().install();
    try {
      spyOn(Math, 'random').and.returnValue(0);
      live.send({ topic: 'lateleagueevents' });
      jasmine.clock().tick(LIVE_RELOAD_MS);
    } finally {
      jasmine.clock().uninstall();
    }
    TestBed.tick();
    http.expectOne('/api/late-league/events/4').flush({ ...detail, standings: [{ userID: 1 }] });
    await settle();

    expect(store.detail()!.standings).toHaveSize(1);
  });

  it('deletes the event, busy meanwhile', () => {
    const done = jasmine.createSpy('done');

    store.delete(4, done);
    expect(store.busy()).toBeTrue();
    http.expectOne({ method: 'POST', url: '/api/late-league/events/4/delete' }).flush(null, { status: 204, statusText: 'No Content' });

    expect(done).toHaveBeenCalled();
    expect(store.busy()).toBeFalse();
    expect(store.error()).toBe('');
  });

  it('says why a delete was refused', () => {
    const done = jasmine.createSpy('done');

    store.delete(4, done);
    http.expectOne('/api/late-league/events/4/delete').flush({ detail: "An event that has started can't be deleted." }, { status: 400, statusText: 'Bad Request' });

    expect(done).not.toHaveBeenCalled();
    expect(store.busy()).toBeFalse();
    expect(store.error()).toBe("An event that has started can't be deleted.");
  });
});
