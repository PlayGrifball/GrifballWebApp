import { ComponentFixture, TestBed } from '@angular/core/testing';
import { provideRouter } from '@angular/router';
import { DateTime } from 'luxon';
import { CalendarMatch } from './calendarMonth';
import { MatchCalendarComponent } from './matchCalendar.component';

describe('MatchCalendarComponent', () => {
  let fixture: ComponentFixture<MatchCalendarComponent>;

  const match = (seasonMatchID: number, local: string, overrides: Partial<CalendarMatch> = {}): CalendarMatch => ({
    seasonMatchID, time: DateTime.fromISO(local), sides: [{ name: 'Red Team', score: null, won: false }, { name: 'Blue Team', score: null, won: false }],
    outcome: null, decided: false, forfeit: false, playoffs: false, timesRescheduled: 0, ...overrides,
  });

  beforeEach(() => {
    jasmine.clock().install().mockDate(new Date(2026, 11, 9, 12));
    TestBed.configureTestingModule({ imports: [MatchCalendarComponent], providers: [provideRouter([])] });
    fixture = TestBed.createComponent(MatchCalendarComponent);
    fixture.componentRef.setInput('of', 12);
  });
  afterEach(() => jasmine.clock().uninstall());

  function show(matches: CalendarMatch[]): void {
    fixture.componentRef.setInput('matches', matches);
    fixture.detectChanges();
  }

  const el = () => fixture.nativeElement as HTMLElement;
  const words = (e: Element | null | undefined) => e?.textContent?.replace(/\s+/g, ' ').trim();
  const title = () => words(el().querySelector('h3'));
  const day = (date: string) => el().querySelector(`time[datetime="${date}"]`)!.closest('li')!;
  const step = (label: string) => el().querySelector<HTMLButtonElement>(`button[aria-label="${label}"]`)!;
  function go(label: string): void {
    step(label).click();
    fixture.detectChanges();
  }

  it("shows this month, today marked, each match on its day with its time, teams and page", () => {
    show([match(31, '2026-12-10T19:30')]);
    expect(title()).toBe('December 2026');
    expect(Array.from(el().querySelectorAll('[data-today="true"] time')).map(t => t.getAttribute('datetime'))).toEqual(['2026-12-09']);
    const link = day('2026-12-10').querySelector('a')!;
    expect(link.getAttribute('href')).toBe('/seasonmatch/31');
    expect(link.getAttribute('data-state')).toBe('upcoming');
    expect(Array.from(link.children).map(words)).toEqual(['7:30 PM', 'Red Team', 'Blue Team']);
  });

  it('shows a result with its scores, the winner marked, and its tags', () => {
    show([match(1, '2026-12-02T20:00', {
      decided: true, forfeit: true, playoffs: true, timesRescheduled: 2,
      sides: [{ name: 'Red Team', score: 2, won: true }, { name: 'Blue Team', score: 1, won: false }],
    }), match(2, '2026-12-03T20:00', { decided: true, timesRescheduled: 1, outcome: 'Won 2–1' })]);
    const link = day('2026-12-02').querySelector('a')!;
    expect(link.getAttribute('data-state')).toBe('final');
    expect(Array.from(link.querySelectorAll('.cal-match__side')).map(s => [words(s), s.getAttribute('data-won')])).toEqual([['Red Team2', 'true'], ['Blue Team1', 'false']]);
    expect(Array.from(link.querySelectorAll('.cal-tag')).map(words)).toEqual(['Playoffs', 'Forfeit', 'Rescheduled 2×']);
    expect(Array.from(day('2026-12-03').querySelectorAll('.cal-tag')).map(words)).toEqual(['Rescheduled']);
    expect(words(day('2026-12-03').querySelector('.cal-match__outcome'))).toBe('Won 2–1');
  });

  it('says a match past its time without a result is waiting for one', () => {
    show([match(1, '2026-12-08T20:00')]);
    const link = day('2026-12-08').querySelector('a')!;
    expect(link.getAttribute('data-state')).toBe('awaiting');
    expect(words(link)).toContain('Awaiting result');
  });

  it("doesn't wait for the result of an imported season's match without one", () => {
    fixture.componentRef.setInput('archived', true);
    show([match(1, '2026-12-08T20:00')]);
    const link = day('2026-12-08').querySelector('a')!;
    expect(link.getAttribute('data-state')).toBe('final');
    expect(words(link)).not.toContain('Awaiting');
  });

  it('goes from the first month with something on it to the last, saying when one between has nothing', () => {
    show([match(1, '2026-11-20T20:00'), match(2, '2027-01-05T20:00')]);
    expect(words(el().querySelector('.hud-empty'))).toBe('Nothing on the calendar in December 2026.');

    go('Next month');
    expect(title()).toBe('January 2027');
    expect(el().querySelector('.hud-empty')).toBeNull();
    expect(step('Next month').disabled).toBeTrue();

    go('Previous month');
    go('Previous month');
    expect(title()).toBe('November 2026');
    expect(step('Previous month').disabled).toBeTrue();
  });

  it('stays on the month gone to when the matches change, and starts over for another season or team', () => {
    show([match(1, '2026-12-10T20:00'), match(2, '2027-01-05T20:00')]);
    go('Next month');
    show([match(1, '2026-12-11T20:00'), match(2, '2027-01-06T20:00')]);
    expect(title()).toBe('January 2027');

    fixture.componentRef.setInput('of', 13);
    fixture.detectChanges();
    expect(title()).toBe('December 2026');
  });

  it('shows notes on their days, and has nowhere to go with nothing on it', () => {
    show([]);
    expect(step('Previous month').disabled).toBeTrue();
    expect(step('Next month').disabled).toBeTrue();

    fixture.componentRef.setInput('notes', [{ name: 'Draft', time: DateTime.fromISO('2026-12-15T20:00') }]);
    fixture.detectChanges();
    expect(words(day('2026-12-15').querySelector('.cal-note'))).toBe('Draft');
    expect(day('2026-12-15').getAttribute('aria-hidden')).toBe('false');
    expect(day('2026-12-16').getAttribute('aria-hidden')).toBe('true');
  });
});
