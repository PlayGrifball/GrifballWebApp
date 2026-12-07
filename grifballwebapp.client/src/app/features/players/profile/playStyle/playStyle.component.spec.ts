import { provideHttpClient, withXhr } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import type { GameCareerSummaryDto, LeaderboardChartsDto } from '@api/models';
import { CHART_ENGINE } from '@shared/charts/loadCharts';
import { PlayStyleComponent } from './playStyle.component';

/** A career for specs: 10 games, 5-5, 100 kills, 20 assists, 10 goals, 30 stops, unless changed. */
function career(changes: Partial<GameCareerSummaryDto> = {}): GameCareerSummaryDto {
  return {
    gameVersionID: null, gameVersionName: null, gameVersionSlug: null, gamesPlayed: 10, gamesDecidedByVote: 0, wins: 5, losses: 5, kills: 100,
    deaths: 50, assists: 20, goals: 10, carrierKills: 30, punches: null, ballKills: null, betrayals: null, damageDealt: null, damageTaken: null,
    exterminations: null, goalsPerGame: 1, hammerKills: null, kdRatio: null, kdSpread: 0, multiKills: null, score: null, seasonsCount: 1,
    sprees: null, stopsPerGame: 3, swordKills: null, winPercent: null, ...changes,
  };
}

describe('PlayStyleComponent', () => {
  let fixture: ComponentFixture<PlayStyleComponent>;
  let http: HttpTestingController;
  const charts: LeaderboardChartsDto = {
    league: career({ gamesPlayed: 100, kills: 500, goals: 100, carrierKills: 300, assists: 200, wins: 50, losses: 50 }),
    leagueByGame: [career({ gameVersionSlug: 'halo3', gamesPlayed: 10, kills: 200 })],
    leaders: [],
  };

  beforeEach(() => {
    TestBed.configureTestingModule({
      providers: [provideHttpClient(withXhr()), provideHttpClientTesting(), { provide: CHART_ENGINE, useValue: () => new Promise(() => undefined) }],
    });
    http = TestBed.inject(HttpTestingController);
    fixture = TestBed.createComponent(PlayStyleComponent);
    fixture.componentRef.setInput('career', career());
    fixture.componentRef.setInput('name', 'Grif');
    fixture.detectChanges();
  });

  afterEach(() => http.verify());

  const label = () => (fixture.nativeElement as HTMLElement).querySelector('app-chart')?.getAttribute('aria-label');
  async function answer(dto: LeaderboardChartsDto | null, status = 200): Promise<void> {
    http.expectOne('/api/leaderboards/charts').flush(dto, { status, statusText: status === 200 ? 'OK' : 'Error' });
    await fixture.whenStable();
    fixture.detectChanges();
  }

  it('sets the player against the league across games, saying each rate', async () => {
    await answer(charts);
    expect(label()).toBe('Grif\'s play style against the league\'s average: Kills / G 10 (league 5), Goals / G 1 (league 1), '
      + 'Carrier stops / G 3 (league 3), Assists / G 2 (league 2), Win % 50 (league 50)');
  });

  it('sets them against the league in the game chosen', async () => {
    fixture.componentRef.setInput('game', 'halo3');
    await answer(charts);
    expect(label()).toContain('Kills / G 10 (league 20)');
  });

  it('draws nothing without the league\'s totals for the game, or before they load', async () => {
    expect(label()).toBeUndefined();
    fixture.componentRef.setInput('game', 'reach');
    await answer(charts);
    expect(label()).toBeUndefined();
  });

  it('draws nothing for a player with under three rates to show', async () => {
    fixture.componentRef.setInput('career', career({ gamesPlayed: 0, wins: 0, losses: 0, goalsPerGame: null, stopsPerGame: null }));
    await answer(charts);
    expect(label()).toBeUndefined();
  });
});
