import { provideHttpClient, withXhr } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { ApplicationRef, signal } from '@angular/core';
import { TestBed } from '@angular/core/testing';
import { MatchReplayRequest, MatchReplayStore } from './matchReplay.store';
import { sampleReplayFile } from './replayFile.testing';

const URL = '/api/matches/m-1/replay?v=2026-10-30T23:40:00Z';
const fileOf = (file: unknown) => new Blob([JSON.stringify(file)], { type: 'application/json' });

describe('MatchReplayStore', () => {
  let store: MatchReplayStore;
  let http: HttpTestingController;

  beforeEach(() => {
    TestBed.configureTestingModule({ providers: [MatchReplayStore, provideHttpClient(withXhr()), provideHttpClientTesting()] });
    store = TestBed.inject(MatchReplayStore);
    http = TestBed.inject(HttpTestingController);
  });

  afterEach(() => http.verify());

  /** Lets an answered resource take its value (the file is read, then a microtask after). */
  const settle = async () => {
    await new Promise(resolve => setTimeout(resolve));
    await TestBed.inject(ApplicationRef).whenStable();
  };

  it('asks for nothing until it has the match and its decode, and says it is loading meanwhile', () => {
    TestBed.tick();
    http.expectNone(() => true);
    expect(store.replay()).toBeNull();
    expect(store.state()).toBe('loading');
  });

  it('loads the replay file named by its decode and reads it', async () => {
    store.request.use(signal<MatchReplayRequest>({ matchID: 'm-1', version: '2026-10-30T23:40:00Z' }));
    TestBed.tick();
    const request = http.expectOne(r => decodeURIComponent(r.urlWithParams) === URL);
    expect(store.state()).toBe('loading');
    request.flush(fileOf(sampleReplayFile()));
    await settle();

    expect(store.state()).toBe('loaded');
    expect(store.replay()!.players.map(p => p.name)).toEqual(['Ana', 'Bo']);
  });

  it('fails for a file in a format the page does not read, and when the server does not answer', async () => {
    const request = signal<MatchReplayRequest>({ matchID: 'm-1', version: '2026-10-30T23:40:00Z' });
    store.request.use(request);
    TestBed.tick();
    http.expectOne(r => decodeURIComponent(r.urlWithParams) === URL).flush(fileOf(sampleReplayFile({ format: 9 })));
    await settle();
    expect(store.state()).toBe('error');
    expect(store.replay()).toBeNull();

    request.set({ matchID: 'm-2', version: 'v2' });
    TestBed.tick();
    http.expectOne(r => decodeURIComponent(r.urlWithParams) === '/api/matches/m-2/replay?v=v2').flush(new Blob(), { status: 500, statusText: 'Server Error' });
    await settle();
    expect(store.state()).toBe('error');
  });
});
