import { provideHttpClient, withXhr } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import type { StandingsRaceDto } from '@api/models';
import { CHART_ENGINE } from '@shared/charts/loadCharts';
import { StandingsRaceComponent } from './standingsRace.component';

describe('StandingsRaceComponent', () => {
  let fixture: ComponentFixture<StandingsRaceComponent>;
  let http: HttpTestingController;

  beforeEach(() => {
    TestBed.configureTestingModule({
      providers: [provideHttpClient(withXhr()), provideHttpClientTesting(), { provide: CHART_ENGINE, useValue: () => new Promise(() => undefined) }],
    });
    http = TestBed.inject(HttpTestingController);
    fixture = TestBed.createComponent(StandingsRaceComponent);
  });

  afterEach(() => http.verify());

  const chart = () => (fixture.nativeElement as HTMLElement).querySelector('app-chart');
  async function load(seasonID: number, race: StandingsRaceDto): Promise<void> {
    fixture.componentRef.setInput('seasonID', seasonID);
    fixture.detectChanges();
    http.expectOne(`/api/seasons/${seasonID}/standings/race`).flush(race);
    await fixture.whenStable();
    fixture.detectChanges();
  }

  it('draws the race from two weeks, tall enough for every team', async () => {
    await load(4, { weeks: [1, 2], teams: [
      { teamID: 1, teamName: 'Reds', places: [2, 1], wins: [0, 2] },
      { teamID: 2, teamName: 'Blues', places: [1, 2], wins: [1, 1] },
    ] });
    expect(chart()!.getAttribute('aria-label')).toBe('Regular-season standings after each of 2 weeks: Reds #2, #1; Blues #1, #2');
    expect((chart()!.querySelector('.chart__box') as HTMLElement).style.height).toBe('280px');
  });

  it('draws nothing for a single week, and asks nothing without a season', async () => {
    fixture.componentRef.setInput('seasonID', 0);
    fixture.detectChanges();
    http.expectNone(() => true);
    await load(5, { weeks: [1], teams: [{ teamID: 1, teamName: 'Reds', places: [1], wins: [1] }] });
    expect(chart()).toBeNull();
  });
});
