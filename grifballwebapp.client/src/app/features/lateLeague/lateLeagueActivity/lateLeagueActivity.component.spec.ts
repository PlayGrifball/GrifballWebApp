import { provideHttpClient, withXhr } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import type { LateLeagueNightDto } from '@api/models';
import { CHART_ENGINE } from '@shared/charts/loadCharts';
import { LateLeagueActivityComponent } from './lateLeagueActivity.component';

describe('LateLeagueActivityComponent', () => {
  let fixture: ComponentFixture<LateLeagueActivityComponent>;
  let http: HttpTestingController;

  beforeEach(() => {
    TestBed.configureTestingModule({
      providers: [provideHttpClient(withXhr()), provideHttpClientTesting(), { provide: CHART_ENGINE, useValue: () => new Promise(() => undefined) }],
    });
    http = TestBed.inject(HttpTestingController);
    fixture = TestBed.createComponent(LateLeagueActivityComponent);
    fixture.detectChanges();
  });

  afterEach(() => http.verify());

  const label = () => (fixture.nativeElement as HTMLElement).querySelector('app-chart')?.getAttribute('aria-label');
  async function answer(nights: LateLeagueNightDto[]): Promise<void> {
    http.expectOne(r => r.url === '/api/late-league/activity' && r.params.get('days') === '60').flush(nights);
    await fixture.whenStable();
    fixture.detectChanges();
  }

  it('draws the last sixty days\' nights, saying the busiest', async () => {
    await answer([{ date: '2026-11-18', matches: 1, players: 2 }, { date: '2026-11-20', matches: 3, players: 6 }, { date: '2026-11-25', matches: 2, players: 4 }]);
    expect(label()).toBe('Late League over the last 60 days: 6 matches on 3 nights, the busiest 2026-11-20 with 3');
  });

  it('draws nothing for fewer than two nights', async () => {
    await answer([{ date: '2026-11-20', matches: 1, players: 2 }]);
    expect(label()).toBeUndefined();
  });
});
