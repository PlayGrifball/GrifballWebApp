import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import type { CourtModelQueueItemDto } from '@api/models';
import { noMaterialAnimations } from '@shared/testing/noMaterialAnimations';
import { CourtModelsComponent } from './courtModels.component';

const version = 'f991948d-cf1e-4288-8ae7-7f3e64c88b74';
const base: CourtModelQueueItemDto = {
  mapAssetID: 'b529f70d-0989-4d74-b688-baf51ca20f60', mapVersionID: version, mapName: 'Sigma Stadium', state: 'Waiting', games: 12,
  queuePosition: 1, askedNextAt: null, requestedAt: null, renderedAt: null, retryAfter: null, error: null,
};
const unnamed: CourtModelQueueItemDto = { ...base, mapAssetID: '11111111-0000-0000-0000-000000000000', mapName: null, games: 3, queuePosition: 2 };
const rendering: CourtModelQueueItemDto = { ...base, mapAssetID: '22222222-0000-0000-0000-000000000000', state: 'Rendering', queuePosition: null, requestedAt: '2026-12-23T01:00:00Z' };
const done: CourtModelQueueItemDto = { ...base, mapAssetID: '33333333-0000-0000-0000-000000000000', state: 'Done', queuePosition: null, renderedAt: '2026-12-22T01:00:00Z' };
const failed: CourtModelQueueItemDto = {
  ...base, mapAssetID: '44444444-0000-0000-0000-000000000000', state: 'Failed', queuePosition: null, error: 'out of memory', retryAfter: '2026-12-23T08:00:00Z',
};

describe('CourtModelsComponent', () => {
  let component: CourtModelsComponent;
  let fixture: ComponentFixture<CourtModelsComponent>;
  let http: HttpTestingController;

  beforeEach(async () => {
    await TestBed.configureTestingModule({
      imports: [CourtModelsComponent],
      providers: [provideHttpClient(), provideHttpClientTesting(), noMaterialAnimations],
    }).compileComponents();

    fixture = TestBed.createComponent(CourtModelsComponent);
    component = fixture.componentInstance;
    http = TestBed.inject(HttpTestingController);
    // ngOnInit (store.load()) runs on the first change detection, not on creation
    fixture.detectChanges();
  });

  afterEach(() => http.verify());

  const element = () => fixture.nativeElement as HTMLElement;
  const show = async (models: CourtModelQueueItemDto[]) => {
    http.expectOne('/api/court-models').flush(models);
    await fixture.whenStable();
    fixture.detectChanges();
  };
  const rows = () => [...element().querySelectorAll('tbody tr')];
  const buttons = (row: Element) => [...row.querySelectorAll('button')].map(b => b.textContent?.trim());

  it('loads the queue on init, with a skeleton meanwhile', async () => {
    expect(component.loading()).toBeTrue();
    expect(element().querySelector('app-skeleton')!.textContent).toContain('Loading court models');

    await show([base]);

    expect(component.loading()).toBeFalse();
    expect(component.models()).toEqual([base]);
  });

  it('lists every map with its place, name or IDs, state, games and what can be asked of it', async () => {
    await show([base, unnamed, rendering, done, failed]);

    const text = rows().map(row => row.textContent ?? '');
    expect(text[0]).toContain('#1');
    expect(text[0]).toContain('Sigma Stadium');
    expect(text[0]).toContain(`version ${version}`);
    expect(text[0]).toContain('12');
    expect(text[1]).toContain('Map 11111111-0000-0000-0000-000000000000');
    expect(text[2]).toContain('Rendering');
    expect(text[3]).toContain('Done');
    expect(text[4]).toContain('out of memory');
    expect(rows().map(buttons)).toEqual([['Render next'], ['Render next'], [], ['Render again'], ['Render next']]);
  });

  it('says there is nothing to render before any replay has a court', async () => {
    await show([]);

    expect(element().textContent).toContain('No replay with a court yet.');
  });

  it('says when the queue could not be loaded', async () => {
    spyOn(console, 'error');
    http.expectOne('/api/court-models').flush('x', { status: 500, statusText: 'Server Error' });
    await fixture.whenStable();
    fixture.detectChanges();

    expect(element().querySelector('[role="alert"]')!.textContent).toContain('Failed to load the court models');
  });

  it('puts a waiting map next, and a finished one is asked for again', async () => {
    await show([unnamed, done]);

    component.toFront(unnamed);
    http.expectOne({ method: 'POST', url: `/api/court-models/${unnamed.mapAssetID}/${version}/render-next` }).flush(null);
    http.expectOne('/api/court-models').flush([unnamed, done]);
    component.toFront(done);
    http.expectOne({ method: 'POST', url: `/api/court-models/${done.mapAssetID}/${version}/render-again` }).flush(null);
    http.expectOne('/api/court-models').flush([unnamed, done]);

    expect(component.busy()).toBeNull();
  });

  it('offers to take an ask back, and to move an asked map ahead of the ones asked since', async () => {
    const front = { ...base, askedNextAt: '2026-12-23T02:00:00Z' };
    const behind = { ...unnamed, askedNextAt: '2026-12-23T01:00:00Z' };
    const again = { ...done, queuePosition: 3, askedNextAt: '2026-12-23T00:00:00Z' };
    await show([front, behind, again]);

    expect(rows().map(buttons)).toEqual([['Cancel'], ['Render next', 'Cancel'], ['Render next', 'Cancel']]);
    expect(rows()[0].textContent).toContain('Asked next');
    expect(rows()[2].textContent).toContain('Asked again');

    component.cancel(behind);
    http.expectOne({ method: 'POST', url: `/api/court-models/${behind.mapAssetID}/${version}/render-next/cancel` }).flush(null);
    http.expectOne('/api/court-models').flush([front, again]);
  });

  it('loads the queue again on refresh', async () => {
    await show([base]);

    element().querySelector<HTMLButtonElement>('.cm-actions button')!.click();

    http.expectOne('/api/court-models').flush([base, unnamed]);
    expect(component.models()).toEqual([base, unnamed]);
  });
});
