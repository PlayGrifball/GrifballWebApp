import { provideHttpClient, withXhr } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { ApplicationRef, signal } from '@angular/core';
import { TestBed } from '@angular/core/testing';
import type { SeasonDto, SeasonRulesDto } from '@api/models';
import { SeasonRulesEditStore } from './seasonRulesEdit.store';

const none: SeasonRulesDto = { seasonID: 12, isPublished: false, content: null, publishedAt: null };

describe('SeasonRulesEditStore', () => {
  let store: SeasonRulesEditStore;
  let http: HttpTestingController;
  let app: ApplicationRef;

  beforeEach(async () => {
    TestBed.configureTestingModule({ providers: [SeasonRulesEditStore, provideHttpClient(withXhr()), provideHttpClientTesting()] });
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

  it('saves, then publishes', () => {
    const done = jasmine.createSpy('done');

    store.saveAndPublish('{"type":"doc"}', () => undefined, done);
    http.expectOne('/api/seasons/12/rules').flush({ ...none, content: '{"type":"doc"}' });
    http.expectOne('/api/seasons/12/rules/publish').flush({ ...none, isPublished: true, content: '{"type":"doc"}' });

    expect(store.rules()?.isPublished).toBeTrue();
    expect(done).toHaveBeenCalledTimes(1);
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
    expect(copy.request.body).toEqual({ fromSeasonID: 9 });
    copy.flush({ ...none, content: '{"type":"doc"}' });

    let url = '';
    store.uploadImage(new File(['x'], 'a.png')).subscribe(u => url = u);
    http.expectOne('/api/blog/images').flush({ blogImageID: 'x', url: '/api/blog/images/x' });
    expect(url).toBe('/api/blog/images/x');
  });
});
