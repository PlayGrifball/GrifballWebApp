import { signal } from '@angular/core';
import { TestBed } from '@angular/core/testing';
import { provideHttpClient, withXhr } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { SourceButtonStore, SourceQuery } from './sourceButton.store';

describe('SourceButtonStore', () => {
  it('counts the sources of the page asked about', async () => {
    TestBed.configureTestingModule({ providers: [provideHttpClient(withXhr()), provideHttpClientTesting(), SourceButtonStore] });
    const store = TestBed.inject(SourceButtonStore);
    const http = TestBed.inject(HttpTestingController);

    store.query.use(signal<SourceQuery | null>({ page: 'Season', key: '4' }));
    expect(store.total()).toBe(0);
    TestBed.tick();
    http.expectOne('/api/sources/Season/4?take=0').flush({ total: 12, rows: [] });
    await new Promise(resolve => setTimeout(resolve));

    expect(store.total()).toBe(12);
    http.verify();
  });
});
