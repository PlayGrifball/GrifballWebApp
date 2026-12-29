import { ChangeDetectionStrategy, Component, computed, inject, input, linkedSignal } from '@angular/core';
import { MatFormFieldModule } from '@angular/material/form-field';
import { MatSelectModule } from '@angular/material/select';
import type { CalendarMatchDto, SeasonCalendarDatesDto } from '@api/models';
import { fromRequiredApiDate } from '@shared/apiDates';
import { missingTeam } from '@shared/missingTeam';
import { SkeletonComponent } from '@shared/skeleton/skeleton.component';
import { CalendarMatch, CalendarNote, isForfeit } from '../matchCalendar/calendarMonth';
import { MatchCalendarComponent } from '../matchCalendar/matchCalendar.component';
import { SeasonCalendarStore } from './seasonCalendar.store';

export interface CalendarTeam {
  teamID: number;
  name: string;
}

/** A season's match as its calendar shows it: both teams (missingTeam for one there isn't), with their scores once it has any. */
export function seasonCalendarMatch(match: CalendarMatchDto, archived: boolean): CalendarMatch {
  return {
    seasonMatchID: match.seasonMatchID,
    time: fromRequiredApiDate(match.time),
    sides: [
      { name: match.homeTeamName ?? missingTeam(archived), score: match.homeScore, won: match.homeResult === 'Won' },
      { name: match.awayTeamName ?? missingTeam(archived), score: match.awayScore, won: match.awayResult === 'Won' },
    ],
    outcome: null,
    decided: match.homeResult !== null || match.awayResult !== null,
    forfeit: isForfeit(match.homeResult, match.awayResult),
    playoffs: match.playoffs,
    timesRescheduled: match.timesRescheduled,
  };
}

/** The season's own dates, as notes on their days. */
export function seasonNotes(dates: SeasonCalendarDatesDto | null): CalendarNote[] {
  if (!dates)
    return [];
  return [
    { name: 'Signups open', time: dates.signupsOpen },
    { name: 'Signups close', time: dates.signupsClose },
    { name: 'Draft', time: dates.draftStart },
    { name: 'Season starts', time: dates.seasonStart },
    { name: 'Season ends', time: dates.seasonEnd },
  ].map(note => ({ name: note.name, time: fromRequiredApiDate(note.time) }));
}

/** The teams with a match on the calendar, by name. */
export function calendarTeams(matches: readonly CalendarMatchDto[]): CalendarTeam[] {
  const names = new Map<number, string>();
  for (const match of matches) {
    if (match.homeTeamID !== null)
      names.set(match.homeTeamID, match.homeTeamName ?? '');
    if (match.awayTeamID !== null)
      names.set(match.awayTeamID, match.awayTeamName ?? '');
  }
  return Array.from(names, ([teamID, name]) => ({ teamID, name })).sort((a, b) => a.name.localeCompare(b.name));
}

/** A season's matches on a calendar, all of them or one team's, with the season's own dates (signups, draft, start and end). */
@Component({
  selector: 'app-season-calendar',
  imports: [MatchCalendarComponent, MatFormFieldModule, MatSelectModule, SkeletonComponent],
  template: `
    @if (firstLoad()) {
      <app-skeleton label="the calendar" shape="block" height="720px" />
    } @else if (failing()) {
      <p class="hud-empty hud-empty--error" role="alert">The calendar couldn't be loaded. Refresh the page to try again.</p>
    } @else {
      <app-match-calendar [of]="seasonID()" [matches]="matches()" [notes]="notes()" [archived]="archived()">
        @if (teams().length > 0) {
          <mat-form-field appearance="outline" class="hud-field-inline season-calendar__team" subscriptSizing="dynamic">
            <mat-label>Team</mat-label>
            <mat-select [value]="teamID()" (selectionChange)="picked.set($event.value)" [canSelectNullableOptions]="true">
              <mat-option [value]="null">All teams</mat-option>
              @for (team of teams(); track team.teamID) {
                <mat-option [value]="team.teamID">{{team.name}}</mat-option>
              }
            </mat-select>
          </mat-form-field>
        }
      </app-match-calendar>
    }
  `,
  styles: `
    :host { display: block; }
    .season-calendar__team { width: min(320px, 100%); }
  `,
  changeDetection: ChangeDetectionStrategy.OnPush,
  providers: [SeasonCalendarStore],
})
export class SeasonCalendarComponent {
  private readonly store = inject(SeasonCalendarStore);

  readonly seasonID = input.required<number>();
  /** Counts the viewer's own changes to the season's matches: the calendar is read again for each. */
  readonly changes = input(0);
  readonly firstLoad = this.store.firstLoad;
  readonly failing = this.store.failing;
  readonly teams = computed(() => calendarTeams(this.store.matches()));
  /** The team picked; null: every team. Another season's calendar starts with every team. */
  readonly picked = linkedSignal<number, number | null>({ source: this.seasonID, computation: () => null });
  /** The team whose matches are shown: the one picked, while it has any on the calendar; null: every team's. */
  readonly teamID = computed(() => this.teams().find(t => t.teamID === this.picked())?.teamID ?? null);
  /** An imported season: the one kind without dates of its own. */
  readonly archived = computed(() => this.store.dates() === null);
  readonly matches = computed(() => {
    const teamID = this.teamID();
    const archived = this.archived();
    return this.store.matches()
      .filter(m => teamID === null || m.homeTeamID === teamID || m.awayTeamID === teamID)
      .map(match => seasonCalendarMatch(match, archived));
  });
  readonly notes = computed(() => seasonNotes(this.store.dates()));

  constructor() {
    this.store.seasonID.use(this.seasonID);
    this.store.changes.use(this.changes);
  }
}
