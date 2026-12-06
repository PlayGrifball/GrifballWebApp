import { ComponentFixture, TestBed } from '@angular/core/testing';
import { provideRouter, Router } from '@angular/router';
import { CHART_ENGINE } from '@shared/charts/loadCharts';
import { chooseOption } from '@shared/testing/matSelect';
import { noMaterialAnimations } from '@shared/testing/noMaterialAnimations';
import { CARD_METRICS } from '../seasonPlayerStats/seasonLeaderboard';
import { SeasonChartsComponent } from './seasonCharts.component';
import { stat } from './seasonStat.stub';

describe('SeasonChartsComponent', () => {
  let fixture: ComponentFixture<SeasonChartsComponent>;
  let router: Router;

  const players = [
    stat(1, 'Grif', { goals: 9, teamName: 'Reds' }),
    stat(2, 'Simmons', { goals: 3, teamName: 'Reds' }),
    stat(3, 'Tucker', { goals: 6, teamName: 'Blues' }),
  ];

  beforeEach(() => {
    TestBed.configureTestingModule({
      providers: [provideRouter([]), noMaterialAnimations, { provide: CHART_ENGINE, useValue: () => new Promise(() => undefined) }],
    });
    router = TestBed.inject(Router);
    spyOn(router, 'navigate').and.resolveTo(true);
    fixture = TestBed.createComponent(SeasonChartsComponent);
    fixture.componentRef.setInput('players', players);
    fixture.componentRef.setInput('lines', players);
    fixture.componentRef.setInput('metrics', CARD_METRICS.filter(m => ['kills', 'goals'].includes(m.id)));
    fixture.detectChanges();
  });

  const el = () => fixture.nativeElement as HTMLElement;
  const label = (id: string) => el().querySelector(`section[aria-labelledby="${id}"] app-chart`)?.getAttribute('aria-label');

  it('starts the leaders chart on goals, and says who leads in words for screen readers', () => {
    expect(label('chart-leaders')).toBe('Goals leaders: Grif 9, Tucker 6, Simmons 3');
  });

  it('shows the leaders of the stat picked', () => {
    chooseOption(fixture, el().querySelector('mat-select')!, 'Kills');
    fixture.detectChanges();
    expect(label('chart-leaders')).toContain('Kills leaders:');
  });

  it('keeps the picked stat when the stats change, and falls back to goals when the season loses it', () => {
    fixture.componentInstance.metric.set('kills');
    fixture.componentRef.setInput('metrics', CARD_METRICS.filter(m => ['kills', 'goals', 'assists'].includes(m.id)));
    fixture.detectChanges();
    expect(fixture.componentInstance.metric()).toBe('kills');
    fixture.componentRef.setInput('metrics', CARD_METRICS.filter(m => m.id === 'goals'));
    fixture.detectChanges();
    expect(fixture.componentInstance.metric()).toBe('goals');
  });

  it('draws the carry chart and the team chart, each with a description', () => {
    expect(label('chart-carry')).toBe('Goals per game against carrier stops per game for 3 players, a bubble each sized by games played');
    expect(label('chart-teams')).toContain('Blues 0.6 goals');
  });

  it('opens the profile of the player whose bar or bubble is clicked', () => {
    // The leader's bar is drawn last
    fixture.componentInstance.openLeader({ name: 'Grif', dataIndex: 2, value: 9 });
    expect(router.navigate).toHaveBeenCalledWith(['/profile', 101]);
    fixture.componentInstance.openPlayer({ seriesName: 'Blues', name: '', dataIndex: 0, value: [0.6, 0.6] });
    expect(router.navigate).toHaveBeenCalledWith(['/profile', 103]);
  });

  it('says so when nobody has the games to rank on the stat', () => {
    fixture.componentRef.setInput('players', [stat(1, 'Few', { gamesPlayed: 1 })]);
    fixture.componentRef.setInput('metrics', CARD_METRICS.filter(m => m.id === 'goalsPerGame'));
    fixture.detectChanges();
    expect(el().textContent).toContain('No player has enough games to rank on Goals / Game.');
    expect(el().querySelector('section[aria-labelledby="chart-carry"]')).toBeNull();
  });

  it('has no leaders chart for a season without a stat to rank, and opens a player without a team', () => {
    fixture.componentRef.setInput('metrics', []);
    fixture.componentRef.setInput('lines', [stat(9, 'Sub', { teamName: null })]);
    fixture.componentRef.setInput('players', [stat(9, 'Sub', { teamName: null }), stat(1, 'Grif')]);
    fixture.detectChanges();
    expect(el().querySelector('section[aria-labelledby="chart-leaders"]')).toBeNull();
    expect(fixture.componentInstance.leaders()).toEqual([]);
    expect(fixture.componentInstance.metricLabel()).toBe('');
    fixture.componentInstance.openPlayer({ seriesName: 'No team', name: '', dataIndex: 0, value: [0, 0] });
    expect(router.navigate).toHaveBeenCalledWith(['/profile', 109]);
  });
});
