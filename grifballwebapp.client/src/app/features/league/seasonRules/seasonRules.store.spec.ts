import { provideHttpClient, withXhr } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { ApplicationRef, signal } from '@angular/core';
import { TestBed } from '@angular/core/testing';
import type { SeasonSummaryDto } from '@api/models';
import { AccountService } from '@core/auth/account.service';
import { LiveService, type LiveMessage } from '@core/live/live.service';
import { of } from 'rxjs';
import { SeasonSummaryService } from '../season/seasonSummary';
import { SeasonRulesStore } from './seasonRules.store';

describe('SeasonRulesStore', () => {
  let store: SeasonRulesStore;
  let http: HttpTestingController;
  let app: ApplicationRef;
  const personID = signal<number | null>(null);
  const watchers: { topics: readonly string[], listener: (message: LiveMessage) => void }[] = [];

  beforeEach(() => {
    watchers.length = 0;
    personID.set(null);
    TestBed.configureTestingModule({
      providers: [SeasonRulesStore, provideHttpClient(withXhr()), provideHttpClientTesting(),
        { provide: AccountService, useValue: { personID, isEventOrganizer: signal(false) } },
        { provide: SeasonSummaryService, useValue: { get: () => of({ seasonName: 'Test season', hasRules: true } as SeasonSummaryDto) } },
        { provide: LiveService, useValue: { watch: (topics: readonly string[], listener: (message: LiveMessage) => void) => { watchers.push({ topics, listener }); return () => undefined; } } }],
    });
    store = TestBed.inject(SeasonRulesStore);
    http = TestBed.inject(HttpTestingController);
    app = TestBed.inject(ApplicationRef);
  });

  afterEach(() => http.verify());

  async function show(seasonID: number): Promise<void> {
    TestBed.runInInjectionContext(() => store.seasonID.use(signal(seasonID)));
    app.tick();
  }

  it('reads a season\'s rules and its summary', async () => {
    await show(12);
    http.expectOne('/api/seasons/12/rules').flush({ seasonID: 12, isPublished: true, content: '{"type":"doc"}' });
    await app.whenStable();

    expect(store.content()).toBe('{"type":"doc"}');
    expect(store.summary()?.seasonName).toBe('Test season');
    expect(store.noSuchSeason()).toBeFalse();
  });

  it('has no content for a season with none yet', async () => {
    await show(12);
    http.expectOne('/api/seasons/12/rules').flush({ seasonID: 12, isPublished: false });
    await app.whenStable();

    expect(store.content()).toBeNull();
    expect(store.noSuchSeason()).toBeFalse();
    expect(store.failed()).toBeFalse();
  });

  it('says there is no such season for a 404, and failed for any other failure', async () => {
    await show(99);
    http.expectOne('/api/seasons/99/rules').flush('', { status: 404, statusText: 'Not Found' });
    await app.whenStable();
    expect(store.noSuchSeason()).toBeTrue();
    expect(store.failed()).toBeFalse();

    await show(12);
    http.expectOne('/api/seasons/12/rules').flush('', { status: 500, statusText: 'Server Error' });
    await app.whenStable();
    expect(store.failed()).toBeTrue();
  });

  it('reads them again for someone else who signs in (a draft is staff\'s)', async () => {
    await show(12);
    http.expectOne('/api/seasons/12/rules').flush({ seasonID: 12, isPublished: false });
    await app.whenStable();

    personID.set(7);
    app.tick();

    http.expectOne('/api/seasons/12/rules').flush({ seasonID: 12, isPublished: false, content: '{"type":"doc"}' });
    await app.whenStable();
    expect(store.content()).toBe('{"type":"doc"}');
  });

  it('watches the season, and reads the rules again when it changes', async () => {
    await show(12);
    http.expectOne('/api/seasons/12/rules').flush({ seasonID: 12, isPublished: false });
    await app.whenStable();
    expect(watchers.map(w => w.topics)).toContain(['season:12']);

    jasmine.clock().install();
    try {
      watchers.at(-1)!.listener({ topic: 'season:12' });
      jasmine.clock().tick(10_000);
    } finally {
      jasmine.clock().uninstall();
    }
    app.tick();

    http.expectOne('/api/seasons/12/rules').flush({ seasonID: 12, isPublished: true, content: '{"type":"doc"}' });
    await app.whenStable();
    expect(store.rules()?.isPublished).toBeTrue();
  });
});
