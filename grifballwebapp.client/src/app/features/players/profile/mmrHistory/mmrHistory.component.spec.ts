import { provideHttpClient, withXhr } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import type { MmrHistoryDto } from '@api/models';
import { CHART_ENGINE } from '@shared/charts/loadCharts';
import { MmrHistoryComponent } from './mmrHistory.component';

describe('MmrHistoryComponent', () => {
  let fixture: ComponentFixture<MmrHistoryComponent>;
  let http: HttpTestingController;

  beforeEach(() => {
    TestBed.configureTestingModule({
      providers: [provideHttpClient(withXhr()), provideHttpClientTesting(), { provide: CHART_ENGINE, useValue: () => new Promise(() => undefined) }],
    });
    http = TestBed.inject(HttpTestingController);
    fixture = TestBed.createComponent(MmrHistoryComponent);
    fixture.componentRef.setInput('userID', 7);
    fixture.detectChanges();
  });

  afterEach(() => http.verify());

  const label = () => (fixture.nativeElement as HTMLElement).querySelector('app-chart')?.getAttribute('aria-label');
  async function answer(dto: MmrHistoryDto | null, status = 200): Promise<void> {
    http.expectOne('/api/users/7/mmr-history').flush(dto, { status, statusText: status === 200 ? 'OK' : 'Not Found' });
    await fixture.whenStable();
    fixture.detectChanges();
  }

  it('draws the player\'s MMR over their games and adjustments', async () => {
    await answer({ start: 1000, current: 1040, points: [
      { at: '2026-10-01T01:00:00Z', mmr: 1025, change: 25, kind: 'Game' },
      { at: '2026-10-02T01:00:00Z', mmr: 1055, change: 30, kind: 'Adjustment' },
      { at: '2026-10-03T01:00:00Z', mmr: 1040, change: -15, kind: 'Game' },
    ] });
    expect(label()).toBe('Late League MMR from 1000 to 1040 over 2 games and 1 other change (staff, low priority, merges)');
  });

  it('draws nothing for a player with no change kept, or no such player', async () => {
    await answer({ start: 1000, current: 1000, points: [] });
    expect(label()).toBeUndefined();
    fixture.componentRef.setInput('userID', 8);
    fixture.detectChanges();
    http.expectOne('/api/users/8/mmr-history').flush(null, { status: 404, statusText: 'Not Found' });
    await fixture.whenStable();
    fixture.detectChanges();
    expect(label()).toBeUndefined();
  });
});
