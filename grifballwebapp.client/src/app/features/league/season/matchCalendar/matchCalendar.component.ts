import { ChangeDetectionStrategy, Component, computed, input, linkedSignal } from '@angular/core';
import { RouterLink } from '@angular/router';
import { pageNow } from '@shared/pageNow';
import { DateTime } from 'luxon';
import { CalendarMatch, CalendarNote, calendarRange, monthDays, openingMonth, timeZoneName } from './calendarMonth';

export type CalendarMatchState = 'upcoming' | 'awaiting' | 'final';

/**
 * Matches on a month's calendar, each linking to its page: a season's (app-season-calendar) or a team's. It opens on this
 * month, or the nearest with something on it, and goes from the first month with something on it to the last.
 */
@Component({
  selector: 'app-match-calendar',
  imports: [RouterLink],
  templateUrl: './matchCalendar.component.html',
  styleUrl: './matchCalendar.component.scss',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class MatchCalendarComponent {
  /** Whose calendar this is (a season's or team's ID): another one's opens on its own month again. */
  readonly of = input.required<number>();
  readonly matches = input.required<readonly CalendarMatch[]>();
  readonly notes = input<readonly CalendarNote[]>([]);
  /** Of an imported season: a match without a result has none on record, and none is coming. */
  readonly archived = input(false);

  readonly weekdays = ['Sun', 'Mon', 'Tue', 'Wed', 'Thu', 'Fri', 'Sat'];

  private readonly now = pageNow();
  private readonly range = computed(() => calendarRange([...this.matches(), ...this.notes()]));
  /** The month gone to; null until then. */
  private readonly picked = linkedSignal<number, DateTime | null>({ source: this.of, computation: () => null });
  readonly month = computed(() => this.picked() ?? openingMonth(this.range(), DateTime.fromMillis(this.now())), { equal: (a, b) => a.equals(b) });
  readonly today = computed(() => DateTime.fromMillis(this.now()).toISODate());
  readonly days = computed(() => monthDays(this.month(), this.matches(), this.notes()));
  readonly hasEntries = computed(() => this.days().some(d => d.matches.length + d.notes.length > 0));
  readonly timeZone = computed(() => timeZoneName(this.month(), this.days()));
  readonly hasEarlier = computed(() => {
    const range = this.range();
    return range !== null && this.month() > range.first;
  });
  readonly hasLater = computed(() => {
    const range = this.range();
    return range !== null && this.month() < range.last;
  });

  /** Goes `months` on (or back, when negative). */
  step(months: number): void {
    this.picked.set(this.month().plus({ months }));
  }

  /** Played, still to come, or past its time with no result yet (an imported season's is over, with a result or not). */
  stateOf(match: CalendarMatch): CalendarMatchState {
    if (match.decided || this.archived())
      return 'final';
    return match.time.toMillis() > this.now() ? 'upcoming' : 'awaiting';
  }
}
