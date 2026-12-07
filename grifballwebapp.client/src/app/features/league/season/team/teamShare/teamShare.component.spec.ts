import { ComponentFixture, TestBed } from '@angular/core/testing';
import { CHART_ENGINE } from '@shared/charts/loadCharts';
import { stat } from '../../seasonCharts/seasonStat.stub';
import { TeamShareComponent } from './teamShare.component';

describe('TeamShareComponent', () => {
  let fixture: ComponentFixture<TeamShareComponent>;

  beforeEach(() => {
    TestBed.configureTestingModule({ providers: [{ provide: CHART_ENGINE, useValue: () => new Promise(() => undefined) }] });
    fixture = TestBed.createComponent(TeamShareComponent);
  });

  const el = () => fixture.nativeElement as HTMLElement;
  const label = () => el().querySelector('app-chart')?.getAttribute('aria-label');

  it('shares out the team\'s goals by player, and its kills or stops when picked', () => {
    fixture.componentRef.setInput('players', [stat(1, 'Grif', { goals: 2, kills: 9 }), stat(2, 'Simmons', { goals: 5, kills: 1 })]);
    fixture.detectChanges();
    expect(label()).toBe('Share of the team\'s goals: Simmons 5, Grif 2');
    const kills = Array.from(el().querySelectorAll('button')).find(b => b.textContent === 'Kills')!;
    kills.click();
    fixture.detectChanges();
    expect(label()).toBe('Share of the team\'s kills: Grif 9, Simmons 1');
    expect(kills.getAttribute('aria-pressed')).toBe('true');
  });

  it('shows nothing until two players have some of the stat', () => {
    fixture.componentRef.setInput('players', [stat(1, 'Grif', { goals: 2 }), stat(2, 'Simmons', { goals: 0 })]);
    fixture.detectChanges();
    expect(el().querySelector('section')).toBeNull();
  });
});
