import { provideHttpClient, withXhr } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import type { ActivityDayDto } from '@api/models';
import { CHART_ENGINE } from '@shared/charts/loadCharts';
import { ActivityCalendarComponent } from './activityCalendar.component';

describe('ActivityCalendarComponent', () => {
  let fixture: ComponentFixture<ActivityCalendarComponent>;
  let http: HttpTestingController;

  beforeEach(() => {
    TestBed.configureTestingModule({
      providers: [provideHttpClient(withXhr()), provideHttpClientTesting(), { provide: CHART_ENGINE, useValue: () => new Promise(() => undefined) }],
    });
    http = TestBed.inject(HttpTestingController);
    fixture = TestBed.createComponent(ActivityCalendarComponent);
    fixture.componentRef.setInput('userID', 7);
    fixture.detectChanges();
  });

  afterEach(() => http.verify());

  const el = () => fixture.nativeElement as HTMLElement;
  const label = () => el().querySelector('app-chart')?.getAttribute('aria-label');
  async function answer(days: ActivityDayDto[]): Promise<void> {
    http.expectOne('/api/users/7/activity').flush(days);
    await fixture.whenStable();
    fixture.detectChanges();
  }

  it('shows the latest year, and another when it is picked', async () => {
    await answer([{ date: '2025-12-30', games: 2 }, { date: '2026-01-02', games: 5 }, { date: '2026-03-01', games: 1 }]);
    expect(label()).toBe('Games played in 2026: 6 games over 2 nights');
    const tabs = Array.from(el().querySelectorAll<HTMLButtonElement>('.hud-tab'));
    expect(tabs.map(t => t.textContent!.trim())).toEqual(['2026', '2025']);
    tabs[1].click();
    fixture.detectChanges();
    expect(label()).toBe('Games played in 2025: 2 games over 1 night');
    expect(tabs[1].getAttribute('aria-pressed')).toBe('true');
  });

  it('has no year tabs for a single year, and shows nothing for a player with no nights', async () => {
    await answer([{ date: '2026-01-02', games: 1 }]);
    expect(el().querySelector('.hud-tab')).toBeNull();
    expect(label()).toBe('Games played in 2026: 1 game over 1 night');

    fixture.componentRef.setInput('userID', 8);
    fixture.detectChanges();
    http.expectOne('/api/users/8/activity').flush([]);
    await fixture.whenStable();
    fixture.detectChanges();
    expect(el().querySelector('section')).toBeNull();
  });
});
