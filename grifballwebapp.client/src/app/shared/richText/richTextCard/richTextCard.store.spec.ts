import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { ApplicationRef, signal } from '@angular/core';
import { TestBed } from '@angular/core/testing';
import { RichTextCardStore } from './richTextCard.store';

describe('RichTextCardStore', () => {
  let store: RichTextCardStore;
  let http: HttpTestingController;
  let app: ApplicationRef;

  beforeEach(() => {
    TestBed.configureTestingModule({ providers: [RichTextCardStore, provideHttpClient(), provideHttpClientTesting()] });
    store = TestBed.inject(RichTextCardStore);
    http = TestBed.inject(HttpTestingController);
    app = TestBed.inject(ApplicationRef);
  });

  afterEach(() => http.verify());

  it('asks for nothing until it has both the kind and the number', () => {
    store.kind.use(signal('season' as const));
    app.tick();

    http.expectNone(() => true);
    expect(store.info()).toBeNull();
  });

  it('reads the page once it has both', async () => {
    store.kind.use(signal('season' as const));
    store.id.use(signal(12));
    app.tick();

    http.expectOne('/api/seasons/12/name').flush('Autumn Brawl');
    await app.whenStable();

    expect(store.info()).toEqual({ title: 'Autumn Brawl', detail: null, link: ['/season', '12'] });
  });
});
