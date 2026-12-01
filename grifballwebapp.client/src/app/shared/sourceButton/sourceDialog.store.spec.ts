import { TestBed } from '@angular/core/testing';
import { provideHttpClient, withXhr } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import type { PageSourceDto } from '@api/models';
import { SourceDialogStore, SourcePageSize } from './sourceDialog.store';

const row = (historicalProvenanceID: number) => ({ historicalProvenanceID }) as PageSourceDto;

describe('SourceDialogStore', () => {
  let store: SourceDialogStore;
  let http: HttpTestingController;
  const query = { page: 'User', key: '9' } as const;

  beforeEach(() => {
    TestBed.configureTestingModule({ providers: [provideHttpClient(withXhr()), provideHttpClientTesting(), SourceDialogStore] });
    store = TestBed.inject(SourceDialogStore);
    http = TestBed.inject(HttpTestingController);
  });

  afterEach(() => http.verify());

  const next = (skip: number) => http.expectOne(`/api/sources/User/9?skip=${skip}&take=${SourcePageSize}`);

  it('adds each page of rows to the ones before', () => {
    store.loadMore(query);
    expect(store.loading()).toBeTrue();
    store.loadMore(query); // nothing more while one is on its way
    next(0).flush({ total: 2, rows: [row(1)] });
    store.loadMore(query);
    next(1).flush({ total: 2, rows: [row(2)] });

    expect(store.rows().map(r => r.historicalProvenanceID)).toEqual([1, 2]);
    expect(store.total()).toBe(2);
    expect(store.loading()).toBeFalse();
  });

  it('says when a load fails, and asks for the same rows again', () => {
    store.loadMore(query);
    next(0).flush('no', { status: 500, statusText: 'Error' });
    expect(store.failed()).toBeTrue();
    expect(store.loading()).toBeFalse();

    store.loadMore(query);
    expect(store.failed()).toBeFalse();
    next(0).flush({ total: 0, rows: [] });
  });
});
