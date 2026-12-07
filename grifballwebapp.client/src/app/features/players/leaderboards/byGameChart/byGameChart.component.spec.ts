import { provideHttpClient, withXhr } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import type { GameCareerSummaryDto, LeaderboardChartsDto } from '@api/models';
import { CHART_ENGINE } from '@shared/charts/loadCharts';
import { ByGameChartComponent } from './byGameChart.component';

const inGame = (gameVersionName: string, goals: number, kills: number) =>
  ({ gameVersionName, goals, kills, gamesPlayed: 1, carrierKills: 0 }) as GameCareerSummaryDto;

describe('ByGameChartComponent', () => {
  let fixture: ComponentFixture<ByGameChartComponent>;
  let http: HttpTestingController;
  const charts: LeaderboardChartsDto = {
    league: null, leagueByGame: [],
    leaders: [
      { userID: 1, gamertag: 'Grif', byGame: [inGame('Halo 3', 5, 1), inGame('Reach', 2, 1)] },
      { userID: 2, gamertag: 'Tucker', byGame: [inGame('Halo 3', 1, 40)] },
    ],
  };

  beforeEach(() => {
    TestBed.configureTestingModule({
      providers: [provideHttpClient(withXhr()), provideHttpClientTesting(), { provide: CHART_ENGINE, useValue: () => new Promise(() => undefined) }],
    });
    http = TestBed.inject(HttpTestingController);
    fixture = TestBed.createComponent(ByGameChartComponent);
  });

  afterEach(() => http.verify());

  const el = () => fixture.nativeElement as HTMLElement;
  const label = () => el().querySelector('app-chart')?.getAttribute('aria-label');

  it('asks for the formats chosen (none named for all), and shows the leaders on the stat picked', async () => {
    fixture.componentRef.setInput('formats', []);
    fixture.detectChanges();
    http.expectOne(r => r.url === '/api/leaderboards/charts' && !r.params.has('formats')).flush(charts);
    await fixture.whenStable();
    fixture.detectChanges();
    expect(label()).toBe('All-time goals leaders by game: Grif 7 (Halo 3 5, Reach 2); Tucker 1 (Halo 3 1)');

    Array.from(el().querySelectorAll<HTMLButtonElement>('.hud-tab')).find(b => b.textContent!.trim() === 'Kills')!.click();
    fixture.detectChanges();
    expect(label()).toBe('All-time kills leaders by game: Tucker 40 (Halo 3 40); Grif 2 (Halo 3 1, Reach 1)');

    fixture.componentRef.setInput('formats', ['Tournament']);
    fixture.detectChanges();
    http.expectOne(r => r.url === '/api/leaderboards/charts' && r.params.getAll('formats')?.join() === 'Tournament').flush({ ...charts, leaders: [] });
    await fixture.whenStable();
    fixture.detectChanges();
    expect(el().querySelector('section')).toBeNull();
  });
});
