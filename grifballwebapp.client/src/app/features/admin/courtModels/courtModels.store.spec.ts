import { provideHttpClient, withXhr } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { MatSnackBar } from '@angular/material/snack-bar';
import type { CourtModelQueueItemDto } from '@api/models';
import { courtModelKey, CourtModelsStore } from './courtModels.store';

const asset = 'b529f70d-0989-4d74-b688-baf51ca20f60';
const version = 'f991948d-cf1e-4288-8ae7-7f3e64c88b74';
const model: CourtModelQueueItemDto = {
  mapAssetID: asset, mapVersionID: version, mapName: 'Sigma Stadium', state: 'Waiting', games: 12, queuePosition: 2,
  askedNextAt: null, requestedAt: null, renderedAt: null, retryAfter: null, error: null,
};
const path = `/api/court-models/${asset}/${version}`;
const refused = [{ title: 'Conflict', detail: 'That court model is being rendered now.' }, { status: 409, statusText: 'Conflict', headers: { 'Content-Type': 'application/problem+json' } }] as const;

describe('CourtModelsStore', () => {
  let store: CourtModelsStore;
  let http: HttpTestingController;
  let snackBar: jasmine.SpyObj<MatSnackBar>;

  beforeEach(() => {
    snackBar = jasmine.createSpyObj('MatSnackBar', ['open']);
    TestBed.configureTestingModule({
      providers: [CourtModelsStore, provideHttpClient(withXhr()), provideHttpClientTesting(), { provide: MatSnackBar, useValue: snackBar }],
    });
    store = TestBed.inject(CourtModelsStore);
    http = TestBed.inject(HttpTestingController);
  });

  afterEach(() => http.verify());

  it('names a map version by both its IDs', () => {
    expect(courtModelKey(model)).toBe(`${asset}/${version}`);
  });

  it('loads the queue, and says when it fails, clearing that on a retry', () => {
    spyOn(console, 'error');
    expect(store.loading()).toBeTrue();
    store.load();
    http.expectOne('/api/court-models').flush('x', { status: 500, statusText: 'Server Error' });
    expect(store.loading()).toBeFalse();
    expect(store.error()).toBe('Failed to load the court models');

    store.load();
    expect(store.loading()).toBeTrue();
    expect(store.error()).toBeNull();
    http.expectOne('/api/court-models').flush([model]);
    expect(store.loading()).toBeFalse();
    expect(store.models()).toEqual([model]);
  });

  it('reloading keeps the list shown while it loads again', () => {
    store.load();
    http.expectOne('/api/court-models').flush([model]);

    store.load();

    expect(store.loading()).toBeFalse();
    expect(store.models()).toEqual([model]);
    http.expectOne('/api/court-models').flush([model]);
  });

  it('puts a map next, busy until the answer, then loads the queue in its new order', () => {
    const moved = { ...model, queuePosition: 1, askedNextAt: '2026-12-23T02:00:00Z' };

    store.renderNext(model);
    expect(store.busy()).toBe(courtModelKey(model));
    http.expectOne({ method: 'POST', url: `${path}/render-next` }).flush(null);

    expect(store.busy()).toBeNull();
    http.expectOne('/api/court-models').flush([moved]);
    expect(store.models()).toEqual([moved]);
  });

  it('asks for a finished model again', () => {
    store.renderAgain({ ...model, state: 'Done' });

    http.expectOne({ method: 'POST', url: `${path}/render-again` }).flush(null);
    http.expectOne('/api/court-models').flush([]);
    expect(snackBar.open).not.toHaveBeenCalled();
  });

  it('takes an ask back', () => {
    store.cancel(model);

    http.expectOne({ method: 'POST', url: `${path}/render-next/cancel` }).flush(null);
    http.expectOne('/api/court-models').flush([]);
    expect(snackBar.open).not.toHaveBeenCalled();
  });

  it('says why an action was refused, and shows the queue as it stands', () => {
    store.renderNext(model);
    http.expectOne(`${path}/render-next`).flush(...refused);

    expect(store.busy()).toBeNull();
    expect(snackBar.open).toHaveBeenCalledWith('That court model is being rendered now.', 'Close');
    http.expectOne('/api/court-models').flush([{ ...model, state: 'Rendering', queuePosition: null }]);
    expect(store.models()![0].state).toBe('Rendering');
  });
});
