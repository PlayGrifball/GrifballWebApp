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

  it('looks for the players\' Spartans only once asked, and keeps those who have a model', async () => {
    TestBed.tick();
    http.expectNone(() => true);
    expect(store.spartans()).toEqual([]);

    store.spartanUsers.use(signal([{ xuid: '1', userID: 7 }, { xuid: '2', userID: 8 }, { xuid: '3', userID: 9 }, { xuid: '4', userID: 10 }, { xuid: '5', userID: 11 }]));
    TestBed.tick();
    expect(store.spartansLoading()).toBeTrue();
    http.expectOne('/api/users/7/spartan').flush({ files: ['glb', 'stance-body', 'fp-arms'], renderedAt: '2026-11-30T10:00:00Z' });
    http.expectOne('/api/users/8/spartan').flush({ files: ['stance-body'], renderedAt: '2026-11-30T10:00:00Z' });
    // One that cannot be read leaves only that player out
    http.expectOne('/api/users/9/spartan').flush(null, { status: 500, statusText: 'Server Error' });
    http.expectOne('/api/users/10/spartan').flush({ files: ['glb', 'glb-lite', 'glb-phone', 'fp-arms'], renderedAt: null });
    // A render made before the first-person arms were
    http.expectOne('/api/users/11/spartan').flush({ files: ['glb'], renderedAt: null });
    await settle();

    expect(store.spartansLoading()).toBeFalse();
    expect(store.spartans()).toEqual([
      // The first-person arms, versioned by the render's time as the model is
      { xuid: '1', url: '/api/users/7/spartan/glb?v=2026-11-30T10%3A00%3A00Z', first: null, arms: '/api/users/7/spartan/fp-arms?v=2026-11-30T10%3A00%3A00Z' },
      // The light model when the render has one, its phone copy to show first, and the first-person arms
      { xuid: '4', url: '/api/users/10/spartan/glb-lite', first: '/api/users/10/spartan/glb-phone', arms: '/api/users/10/spartan/fp-arms' },
      { xuid: '5', url: '/api/users/11/spartan/glb', first: null, arms: null },
    ]);
  });

  it('gives a phone a render\'s phone copy, whose pictures are as small as a phone keeps them, else its light model', async () => {
    spyOn(window, 'matchMedia').and.callFake(query => ({ matches: query === '(pointer: coarse)' }) as MediaQueryList);
    store.spartanUsers.use(signal([{ xuid: '1', userID: 7 }, { xuid: '2', userID: 8 }]));
    TestBed.tick();
    http.expectOne('/api/users/7/spartan').flush({ files: ['glb', 'glb-lite', 'glb-phone', 'fp-arms'], renderedAt: null });
    // A render made before the phone copies were
    http.expectOne('/api/users/8/spartan').flush({ files: ['glb', 'glb-lite', 'fp-arms'], renderedAt: null });
    await settle();

    expect(store.spartans().map(spartan => spartan.url)).toEqual(['/api/users/7/spartan/glb-phone', '/api/users/8/spartan/glb-lite']);
    // The phone copy is all a phone gets: nothing comes before it
    expect(store.spartans().map(spartan => spartan.first)).toEqual([null, null]);
  });

  it('asks for nothing when no player has an account', async () => {
    store.spartanUsers.use(signal([]));
    TestBed.tick();
    await settle();

    http.expectNone(() => true);
    expect(store.spartans()).toEqual([]);
  });

  it('gives a weapon class\'s clips, or how long to wait for them, or that there are none', async () => {
    const hammer = store.clips('hammer');
    http.expectOne('/api/spartan-animations/hammer').flush(new Blob(['glTF']));
    expect(await (await hammer as Blob).text()).toBe('glTF');

    // Not ready yet: the wait the server names, within reason, or half a minute when it names none (or a date)
    const waits: (number | Blob | null)[] = [];
    for (const said of ['7', '0', '-5', '86400', 'Wed, 16 Dec 2026 02:00:00 GMT', null]) {
      const sword = store.clips('sword');
      http.expectOne('/api/spartan-animations/sword').flush(new Blob(), { status: 503, statusText: 'Service Unavailable', headers: said === null ? {} : { 'Retry-After': said } });
      waits.push(await sword);
    }
    expect(waits).toEqual([7, 0, 0, 300, 30, 30]);

    // Any other failure: none to be had
    const ball = store.clips('ball');
    http.expectOne('/api/spartan-animations/ball').flush(new Blob(), { status: 404, statusText: 'Not Found' });
    expect(await ball).toBeNull();
  });
  it('gives a weapon class\'s first-person clips, or how long to wait for them, or that there are none', async () => {
    const hammer = store.firstPersonClips('hammer');
    http.expectOne('/api/first-person-animations/hammer').flush(new Blob(['glTF']));
    expect(await (await hammer as Blob).text()).toBe('glTF');

    const sword = store.firstPersonClips('sword');
    http.expectOne('/api/first-person-animations/sword').flush(new Blob(), { status: 503, statusText: 'Service Unavailable', headers: { 'Retry-After': '12' } });
    expect(await sword).toBe(12);

    const ball = store.firstPersonClips('ball');
    http.expectOne('/api/first-person-animations/ball').flush(new Blob(), { status: 404, statusText: 'Not Found' });
    expect(await ball).toBeNull();
  });

  it('gives the medals\' pictures, or that there are none', async () => {
    const pictures = store.medals();
    http.expectOne('/api/objects/medals').flush(new Blob(['glTF']));
    expect(await pictures).toBeInstanceOf(Blob);
    const none = store.medals();
    http.expectOne('/api/objects/medals').flush(new Blob(), { status: 503, statusText: 'Service Unavailable' });
    expect(await none).toBeNull();
  });

  it('gives the ball model, or how long to wait for it, or that there is none, and keeps it once it has come', async () => {
    const notReady = store.ballModel();
    http.expectOne('/api/objects/ball').flush(new Blob(), { status: 503, statusText: 'Service Unavailable', headers: { 'Retry-After': '7' } });
    expect(await notReady).toBe(7);

    const missing = store.ballModel();
    http.expectOne('/api/objects/ball').flush(new Blob(), { status: 500, statusText: 'Server Error' });
    expect(await missing).toBeNull();

    const first = store.ballModel();
    http.expectOne('/api/objects/ball').flush(new Blob(['glTF']));
    expect(await (await first as Blob).text()).toBe('glTF');

    // Kept: the theater turned from and back to does not fetch it again
    expect(await (await store.ballModel() as Blob).text()).toBe('glTF');
    http.expectNone('/api/objects/ball');
  });
});
