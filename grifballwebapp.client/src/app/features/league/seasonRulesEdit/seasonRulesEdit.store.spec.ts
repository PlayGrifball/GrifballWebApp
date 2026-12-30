import { provideHttpClient, withXhr } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { ApplicationRef, signal } from '@angular/core';
import { TestBed } from '@angular/core/testing';
import type { SeasonDto, SeasonRulesDto } from '@api/models';
import { LiveService, type LiveMessage } from '@core/live/live.service';
import { SeasonRulesEditStore } from './seasonRulesEdit.store';

const none: SeasonRulesDto = { seasonID: 12, isPublished: false, content: null, publishedAt: null, version: null };

describe('SeasonRulesEditStore', () => {
  let store: SeasonRulesEditStore;
  let http: HttpTestingController;
  let app: ApplicationRef;
  const watchers: ((message: LiveMessage) => void)[] = [];

  beforeEach(async () => {
    TestBed.configureTestingModule({ providers: [SeasonRulesEditStore, provideHttpClient(withXhr()), provideHttpClientTesting(),
      { provide: LiveService, useValue: { watch: (_topics: readonly string[], listener: (message: LiveMessage) => void) => { watchers.push(listener); return () => undefined; } } }] });
    watchers.length = 0;
    store = TestBed.inject(SeasonRulesEditStore);
    http = TestBed.inject(HttpTestingController);
    app = TestBed.inject(ApplicationRef);
    TestBed.runInInjectionContext(() => store.seasonID.use(signal(12)));
    app.tick();
    http.expectOne('/api/seasons/12/rules').flush(none);
    http.expectOne('/api/seasons/12/settings').flush({ seasonID: 12, seasonName: 'Test season' } as SeasonDto);
    http.expectOne('/api/seasons/settings').flush([{ seasonID: 12 }, { seasonID: 9, seasonName: 'Older season' }] as SeasonDto[]);
    await app.whenStable();
  });

  afterEach(() => http.verify());

  it("loads the season's rules and name, and the other seasons to copy from", () => {
    expect(store.rules()).toEqual(none);
    expect(store.seasonName()).toBe('Test season');
    expect(store.otherSeasons().map(s => s.seasonID)).toEqual([9]);
    expect(store.missing()).toBeFalse();
  });

  it('takes what a save answers as the rules, and is busy until it is done', () => {
    const saved = jasmine.createSpy('saved');

    store.save('{"type":"doc"}', saved);
    expect(store.busy()).toBeTrue();
    http.expectOne('/api/seasons/12/rules').flush({ ...none, content: '{"type":"doc"}' });

    expect(store.busy()).toBeFalse();
    expect(store.rules()?.content).toBe('{"type":"doc"}');
    expect(saved).toHaveBeenCalledTimes(1);
  });

  it('saves against the version it read, and the next save against the version the last answered', () => {
    store.save('{"type":"doc"}', () => undefined);
    const first = http.expectOne('/api/seasons/12/rules');
    expect(first.request.body).toEqual({ content: '{"type":"doc"}', version: null });
    first.flush({ ...none, content: '{"type":"doc"}', version: 'v1' });

    store.save('{"type":"doc","x":1}', () => undefined);
    const second = http.expectOne('/api/seasons/12/rules');
    expect(second.request.body).toEqual({ content: '{"type":"doc","x":1}', version: 'v1' });
    second.flush({ ...none, content: '{"type":"doc","x":1}', version: 'v2' });
  });

  it('refused as a conflict (409), reads what is there and says it changed under the writer; adopting it lets the next save through', async () => {
    store.save('mine', () => undefined);
    http.expectOne('/api/seasons/12/rules').flush({ detail: 'Someone else changed these rules.' }, { status: 409, statusText: 'Conflict' });
    app.tick();
    http.expectOne('/api/seasons/12/rules').flush({ ...none, content: 'theirs', version: 'v5' });
    await app.whenStable();

    expect(store.error()).toBe('Someone else changed these rules.');
    expect(store.changedUnderIt()).toBeTrue();
    store.adopt();
    expect(store.changedUnderIt()).toBeFalse();
    store.save('mine', () => undefined);
    expect(http.expectOne('/api/seasons/12/rules').request.body).toEqual({ content: 'mine', version: 'v5' });
  });

  it("notices another's change that arrives live, and not its own", async () => {
    jasmine.clock().install();
    try {
      watchers.at(-1)!({ topic: 'season:12' });
      jasmine.clock().tick(10_000);
    } finally {
      jasmine.clock().uninstall();
    }
    app.tick();
    http.expectOne('/api/seasons/12/rules').flush({ ...none, content: 'theirs', version: 'v8' });
    await app.whenStable();

    expect(store.changedUnderIt()).toBeTrue();
  });

  it('saves, then publishes', () => {
    const done = jasmine.createSpy('done');

    store.saveAndPublish('{"type":"doc"}', () => undefined, done);
    http.expectOne('/api/seasons/12/rules').flush({ ...none, content: '{"type":"doc"}' });
    http.expectOne('/api/seasons/12/rules/publish').flush({ ...none, isPublished: true, content: '{"type":"doc"}' });

    expect(store.rules()?.isPublished).toBeTrue();
    expect(done).toHaveBeenCalledTimes(1);
  });

  it('stays busy from the save to the answer of the publish, so no button comes back in between', () => {
    store.saveAndPublish('{"type":"doc"}', () => undefined, () => undefined);
    http.expectOne('/api/seasons/12/rules').flush({ ...none, content: '{"type":"doc"}', version: 'v1' });

    expect(store.busy()).toBeTrue();
    http.expectOne('/api/seasons/12/rules/publish').flush({ ...none, isPublished: true, content: '{"type":"doc"}', version: 'v2' });
    expect(store.busy()).toBeFalse();
  });

  it('does not publish what it could not save, and says why', () => {
    store.saveAndPublish('x', () => undefined, () => undefined);
    http.expectOne('/api/seasons/12/rules').flush({ detail: 'The text is too long.' }, { status: 400, statusText: 'Bad Request' });

    http.expectNone('/api/seasons/12/rules/publish');
    expect(store.error()).toBe('The text is too long.');
    expect(store.busy()).toBeFalse();
  });

  it('unpublishes, copies and uploads through the same endpoints as the site', () => {
    store.unpublish();
    http.expectOne('/api/seasons/12/rules/unpublish').flush(none);
    store.copyFrom(9, () => undefined);
    const copy = http.expectOne('/api/seasons/12/rules/copy');
    expect(copy.request.body).toEqual({ fromSeasonID: 9, version: null });
    copy.flush({ ...none, content: '{"type":"doc"}' });

    let url = '';
    store.uploadImage(new File(['x'], 'a.png')).subscribe(u => url = u);
    http.expectOne('/api/blog/images').flush({ blogImageID: 'x', url: '/api/blog/images/x' });
    expect(url).toBe('/api/blog/images/x');
  });
});

describe('SeasonRulesEditStore with the seasons list failing', () => {
  it('offers no other seasons to copy from, and still loads the rules', async () => {
    TestBed.configureTestingModule({ providers: [SeasonRulesEditStore, provideHttpClient(withXhr()), provideHttpClientTesting(),
      { provide: LiveService, useValue: { watch: () => () => undefined } }] });
    const store = TestBed.inject(SeasonRulesEditStore);
    const http = TestBed.inject(HttpTestingController);
    const app = TestBed.inject(ApplicationRef);
    TestBed.runInInjectionContext(() => store.seasonID.use(signal(12)));
    app.tick();
    http.expectOne('/api/seasons/12/rules').flush(none);
    http.expectOne('/api/seasons/12/settings').flush({ seasonID: 12, seasonName: 'Test season' } as SeasonDto);
    http.expectOne('/api/seasons/settings').flush('', { status: 500, statusText: 'Server Error' });
    await app.whenStable();

    expect(store.otherSeasons()).toEqual([]);
    expect(store.rules()).toEqual(none);
    http.verify();
  });
});
