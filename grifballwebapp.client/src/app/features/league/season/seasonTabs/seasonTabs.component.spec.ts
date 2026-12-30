import { ComponentFixture, TestBed } from '@angular/core/testing';
import { provideRouter } from '@angular/router';
import { SeasonTabsComponent } from './seasonTabs.component';

describe('SeasonTabsComponent', () => {
  let fixture: ComponentFixture<SeasonTabsComponent>;

  beforeEach(async () => {
    await TestBed.configureTestingModule({
      imports: [SeasonTabsComponent],
      providers: [provideRouter([])],
    }).compileComponents();
    fixture = TestBed.createComponent(SeasonTabsComponent);
    fixture.componentRef.setInput('seasonID', 7);
    fixture.componentRef.setInput('active', 'schedule');
    fixture.detectChanges();
  });

  const links = () => Array.from((fixture.nativeElement as HTMLElement).querySelectorAll('a'));

  it('links every section of the season, with Leaderboards to the left of Player grades', () => {
    expect(links().map(a => [a.textContent!.trim(), a.getAttribute('href')])).toEqual([
      ['Overview', '/season/7'],
      ['Schedule', '/season/7?tab=schedule'],
      ['Bracket', '/season/7?tab=bracket'],
      ['Teams', '/season/7/teams'],
      ['Leaderboards', '/season/7/leaderboards'],
      ['Player grades', '/season/7/playergrades'],
      ['Signups', '/season/7/signups'],
    ]);
  });

  it('marks only the active section as the current page', () => {
    const current = links().filter(a => a.getAttribute('aria-current') === 'page');
    expect(current.map(a => a.textContent!.trim())).toEqual(['Schedule']);
    expect(current[0].classList).toContain('hud-tab--active');
  });

  it('links the new season when the page moves to another', () => {
    fixture.componentRef.setInput('seasonID', 9);
    fixture.detectChanges();
    expect(links().map(a => a.getAttribute('href'))).toEqual([
      '/season/9', '/season/9?tab=schedule', '/season/9?tab=bracket', '/season/9/teams', '/season/9/leaderboards', '/season/9/playergrades', '/season/9/signups',
    ]);
  });

  it('hides Leaderboards when showLeaderboards is false unless Leaderboards is active', () => {
    fixture.componentRef.setInput('showLeaderboards', false);
    fixture.detectChanges();
    expect(links().map(a => a.textContent!.trim())).toEqual([
      'Overview', 'Schedule', 'Bracket', 'Teams', 'Player grades', 'Signups',
    ]);

    fixture.componentRef.setInput('active', 'leaderboards');
    fixture.detectChanges();
    expect(links().map(a => a.textContent!.trim())).toContain('Leaderboards');
  });

  it('shows the Rules tab, last, only when the season has published rules or it is the active page', () => {
    expect(links().map(a => a.textContent!.trim())).not.toContain('Rules');

    fixture.componentRef.setInput('showRules', true);
    fixture.detectChanges();
    expect(links().map(a => [a.textContent!.trim(), a.getAttribute('href')]).at(-1)).toEqual(['Rules', '/season/7/rules']);

    fixture.componentRef.setInput('showRules', false);
    fixture.componentRef.setInput('active', 'rules');
    fixture.detectChanges();
    expect(links().map(a => a.textContent!.trim())).toContain('Rules');
  });
});

