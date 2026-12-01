import { ComponentFixture, TestBed } from '@angular/core/testing';
import { provideHttpClient, withXhr } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { MAT_DIALOG_DATA } from '@angular/material/dialog';
import type { PageSourceDto } from '@api/models';
import { bySource, SourceDialogComponent } from './sourceDialog.component';

const row = (id: number, overrides: Partial<PageSourceDto> = {}): PageSourceDto => ({
  historicalProvenanceID: id, entity: 'Team', entityKey: '7', kind: 'Created', sourceID: 'wl23', sourceTitle: 'Winter League 2023',
  sourceUrl: 'https://example.test/wl23', sheet: 'Stats', cells: 'A5:K5', cellsUrl: 'https://example.test/wl23#A5', value: 'Hammers | 4',
  detail: 'Standings of Hammers', ...overrides,
});

describe('bySource', () => {
  it('splits the rows where the source changes, keeping their order', () => {
    const groups = bySource([row(1), row(2, { sourceID: 'b' }), row(3)]);

    expect(groups.map(g => [g.sourceID, g.rows.map(r => r.historicalProvenanceID)])).toEqual([['wl23', [1]], ['b', [2]], ['wl23', [3]]]);
  });
});

describe('SourceDialogComponent', () => {
  let fixture: ComponentFixture<SourceDialogComponent>;
  let http: HttpTestingController;

  beforeEach(() => {
    TestBed.configureTestingModule({
      providers: [provideHttpClient(withXhr()), provideHttpClientTesting(), { provide: MAT_DIALOG_DATA, useValue: { page: 'Team', key: '7' } }],
    });
    http = TestBed.inject(HttpTestingController);
    fixture = TestBed.createComponent(SourceDialogComponent);
  });

  afterEach(() => http.verify());

  const element = () => fixture.nativeElement as HTMLElement;
  const text = () => element().textContent!;
  const links = () => [...element().querySelectorAll('a')].map(a => a.getAttribute('href'));
  const request = (skip: number) => http.expectOne(`/api/sources/Team/7?skip=${skip}&take=100`);

  it('lists each source with its cells, text and why, and shows more when asked', async () => {
    request(0).flush({ total: 3, rows: [row(1), row(2, { entity: 'Unlisted', sourceID: 'other', sourceTitle: null, sourceUrl: null, cellsUrl: null, value: null, detail: null })] });
    await fixture.whenStable();

    expect(links()).toEqual(['https://example.test/wl23', 'https://example.test/wl23#A5']);
    expect(text()).toContain('Stats · A5:K5');
    expect(text()).toContain('Hammers | 4');
    expect(text()).toContain('Standings of Hammers');
    expect(text()).toContain('other');
    expect(text()).toContain('Unlisted');

    const more = [...element().querySelectorAll('button')].find(b => b.textContent!.includes('Show more (2 of 3)'))!;
    more.click();
    request(2).flush({ total: 3, rows: [row(3, { sheet: null, cells: null })] });
    await fixture.whenStable();

    expect(element().querySelectorAll('.src-item')).toHaveSize(3);
    expect(text()).not.toContain('Show more');
  });

  it('has an × named Close for a short screen, beside the button at the end', async () => {
    request(0).flush({ total: 0, rows: [] });
    await fixture.whenStable();

    expect(element().querySelector('.src-x')!.getAttribute('aria-label')).toBe('Close');
    expect(element().querySelector('.src-close')!.textContent!.trim()).toBe('Close');
  });

  it('says when the sources cannot be loaded, and tries again', async () => {
    request(0).flush('no', { status: 500, statusText: 'Error' });
    await fixture.whenStable();
    expect(text()).toContain('couldn\'t be loaded');

    [...element().querySelectorAll('button')].find(b => b.textContent!.includes('Try again'))!.click();
    request(0).flush({ total: 0, rows: [] });
    await fixture.whenStable();
    expect(text()).not.toContain('couldn\'t be loaded');
  });
});
