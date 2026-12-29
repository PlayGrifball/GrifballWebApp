import { provideHttpClient, withXhr } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import { By } from '@angular/platform-browser';
import { provideRouter } from '@angular/router';
import type { CalendarMatchDto, SeasonCalendarDto } from '@api/models';
import { chooseOption, optionLabels } from '@shared/testing/matSelect';
import { MatchCalendarComponent } from '../matchCalendar/matchCalendar.component';
import { SeasonCalendarComponent, seasonCalendarMatch, seasonNotes } from './seasonCalendar.component';

const match = (seasonMatchID: number, overrides: Partial<CalendarMatchDto> = {}): CalendarMatchDto => ({
  seasonMatchID, time: '2026-12-02T19:30:00Z', playoffs: false, homeTeamID: 1, homeTeamName: 'Red Team', homeScore: null, homeResult: null,
  awayTeamID: 2, awayTeamName: 'Blue Team', awayScore: null, awayResult: null, timesRescheduled: 0, ...overrides,
});
const dates = { signupsOpen: '2026-11-01T17:00:00Z', signupsClose: '2026-11-08T17:00:00Z', draftStart: '2026-11-10T17:00:00Z', seasonStart: '2026-11-15T17:00:00Z', seasonEnd: '2027-01-15T17:00:00Z' };

describe('SeasonCalendarComponent', () => {
  let fixture: ComponentFixture<SeasonCalendarComponent>;
  let http: HttpTestingController;

  beforeEach(() => {
    TestBed.configureTestingModule({
      imports: [SeasonCalendarComponent],
      providers: [provideHttpClient(withXhr()), provideHttpClientTesting(), provideRouter([])],
    });
    http = TestBed.inject(HttpTestingController);
    fixture = TestBed.createComponent(SeasonCalendarComponent);
    fixture.componentRef.setInput('seasonID', 4);
    fixture.detectChanges();
  });
  afterEach(() => http.verify());

  async function answer(seasonID: number, calendar: SeasonCalendarDto): Promise<void> {
    http.expectOne(`/api/seasons/${seasonID}/matches/calendar`).flush(calendar);
    await fixture.whenStable();
    fixture.detectChanges();
  }

  const el = () => fixture.nativeElement as HTMLElement;
  const calendar = () => fixture.debugElement.query(By.directive(MatchCalendarComponent)).componentInstance as MatchCalendarComponent;
  const shown = () => calendar().matches().map(m => m.seasonMatchID);
  const select = () => el().querySelector('mat-select')!;

  it("shows a skeleton, then the season's matches and dates", async () => {
    expect(el().querySelector('app-skeleton')).not.toBeNull();
    await answer(4, { dates, matches: [match(1), match(2)] });
    expect(el().querySelector('app-skeleton')).toBeNull();
    expect(calendar().of()).toBe(4);
    expect(shown()).toEqual([1, 2]);
    expect(calendar().notes().map(n => n.name)).toEqual(['Signups open', 'Signups close', 'Draft', 'Season starts', 'Season ends']);
  });

  it("shows one team's matches when it is picked, home or away, and every team's again for another season", async () => {
    await answer(4, { dates: null, matches: [
      match(1), match(2, { homeTeamID: 3, homeTeamName: 'Gold Team' }), match(3, { homeTeamID: 3, homeTeamName: 'Gold Team', awayTeamID: null, awayTeamName: null }),
    ] });
    expect(optionLabels(fixture, select())).toEqual(['All teams', 'Blue Team', 'Gold Team', 'Red Team']);
    chooseOption(fixture, select(), 'Blue Team');
    expect(shown()).toEqual([1, 2]);
    chooseOption(fixture, select(), 'All teams');
    expect(shown()).toEqual([1, 2, 3]);

    chooseOption(fixture, select(), 'Gold Team');
    fixture.componentRef.setInput('seasonID', 5);
    fixture.detectChanges();
    await answer(5, { dates: null, matches: [match(9)] });
    expect(shown()).toEqual([9]);
  });

  it('shows every team again when the one picked has nothing left on the calendar', async () => {
    await answer(4, { dates, matches: [match(1), match(2, { homeTeamID: 3, homeTeamName: 'Gold Team' })] });
    chooseOption(fixture, select(), 'Gold Team');
    expect(shown()).toEqual([2]);

    fixture.componentRef.setInput('changes', 1);
    fixture.detectChanges();
    await answer(4, { dates, matches: [match(1)] });
    expect(fixture.componentInstance.teamID()).toBeNull();
    expect(shown()).toEqual([1]);
  });

  it("takes a season without dates of its own as an imported one", async () => {
    await answer(4, { dates: null, matches: [match(1)] });
    expect(calendar().archived()).toBeTrue();
  });

  it('has no team to pick without matches', async () => {
    await answer(4, { dates: null, matches: [] });
    expect(el().querySelector('mat-select')).toBeNull();
    expect(shown()).toEqual([]);
  });

  it('says when it could not be loaded', async () => {
    http.expectOne('/api/seasons/4/matches/calendar').flush(null, { status: 500, statusText: 'Server Error' });
    await fixture.whenStable();
    fixture.detectChanges();
    expect(el().querySelector('[role="alert"]')!.textContent).toContain("The calendar couldn't be loaded.");
  });
});

describe('seasonCalendarMatch', () => {
  it('has both teams with their scores, the winner marked', () => {
    const shown = seasonCalendarMatch(match(1, { homeScore: 2, homeResult: 'Won', awayScore: 1, awayResult: 'Loss', playoffs: true, timesRescheduled: 1 }), false);
    expect(shown.sides).toEqual([{ name: 'Red Team', score: 2, won: true }, { name: 'Blue Team', score: 1, won: false }]);
    expect([shown.decided, shown.forfeit, shown.playoffs, shown.timesRescheduled, shown.outcome]).toEqual([true, false, true, 1, null]);
    expect(shown.time.toMillis()).toBe(Date.parse('2026-12-02T19:30:00Z'));
  });

  it("has TBD for a team still to come, and an unknown one in an imported season", () => {
    const names = (archived: boolean) => seasonCalendarMatch(match(1, { awayTeamID: null, awayTeamName: null }), archived).sides.map(s => s.name);
    expect(names(false)).toEqual(['Red Team', 'TBD']);
    expect(names(true)).toEqual(['Red Team', 'Unknown team']);
    expect(seasonCalendarMatch(match(1, { homeTeamID: null, homeTeamName: null }), true).sides.map(s => s.name)).toEqual(['Unknown team', 'Blue Team']);
  });

  it('says a forfeit', () => {
    expect(seasonCalendarMatch(match(1, { homeResult: 'Forfeit', awayResult: 'Won' }), false).forfeit).toBeTrue();
  });
});

describe('seasonNotes', () => {
  it('has none for a season without dates of its own', () => {
    expect(seasonNotes(null)).toEqual([]);
  });
});
