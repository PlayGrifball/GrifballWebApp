import { ChangeDetectionStrategy, Component, computed, effect, inject, input, untracked } from '@angular/core';
import { takeUntilDestroyed, toSignal } from '@angular/core/rxjs-interop';
import { FormControl, FormGroup, ReactiveFormsModule, Validators } from '@angular/forms';
import { MatButtonModule } from '@angular/material/button';
import { MatFormFieldModule } from '@angular/material/form-field';
import { MatInputModule } from '@angular/material/input';
import { MatSelectModule } from '@angular/material/select';
import { Router, RouterLink } from '@angular/router';
import type { LateLeagueEventDto, LateLeagueEventMetric } from '@api/models';
import { fromLeagueInput, toLeagueInput } from '@shared/leagueTime';
import { SkeletonComponent } from '@shared/skeleton/skeleton.component';
import { METRIC_OPTIONS } from '../lateLeagueEventText';
import { LateLeagueEventFormStore } from './lateLeagueEventForm.store';

/** The route's event ID; none on /late-league/events/new. */
export function optionalID(value: string | number | undefined): number | undefined {
  return value === undefined ? undefined : Number(value);
}

/** Making a Late League event, or changing one: its name, description, window (typed and shown in league time; the API takes UTC), metric, minimum games and, for a medal event, its medal. */
@Component({
  selector: 'app-late-league-event-form',
  imports: [ReactiveFormsModule, RouterLink, MatButtonModule, MatFormFieldModule, MatInputModule, MatSelectModule, SkeletonComponent],
  templateUrl: './lateLeagueEventForm.component.html',
  styleUrl: './lateLeagueEventForm.component.scss',
  changeDetection: ChangeDetectionStrategy.OnPush,
  providers: [LateLeagueEventFormStore],
})
export class LateLeagueEventFormComponent {
  private readonly store = inject(LateLeagueEventFormStore);
  private readonly router = inject(Router);

  readonly eventID = input<number | undefined, string | number | undefined>(undefined, { transform: optionalID });

  readonly event = this.store.event;
  readonly firstLoad = this.store.firstLoad;
  readonly failed = this.store.failed;
  readonly missing = this.store.missing;
  readonly medals = this.store.medals;
  readonly medalsFailed = this.store.medalsFailed;
  readonly busy = this.store.busy;
  readonly error = this.store.error;
  readonly isNew = computed(() => this.eventID() === undefined);
  /** There is something to fill in: a new event, or the one asked for has loaded. */
  readonly ready = computed(() => this.isNew() || this.event() !== null);
  /** Once an event has started, its metric, medal and start stay. */
  readonly locked = computed(() => {
    const event = this.event();
    return event !== null && event.phase !== 'Upcoming';
  });
  readonly metrics = METRIC_OPTIONS;

  readonly form = new FormGroup({
    name: new FormControl('', { nonNullable: true, validators: [Validators.required] }),
    description: new FormControl('', { nonNullable: true }),
    startsAt: new FormControl('', { nonNullable: true, validators: [Validators.required] }),
    endsAt: new FormControl('', { nonNullable: true, validators: [Validators.required] }),
    metric: new FormControl<LateLeagueEventMetric>('Wins', { nonNullable: true }),
    minGames: new FormControl(0, { nonNullable: true }),
    medalID: new FormControl<number | null>(null),
  });
  private readonly metric = toSignal(this.form.controls.metric.valueChanges, { initialValue: this.form.controls.metric.value });
  /** A medal event picks its medal. */
  readonly isMedal = computed(() => this.metric() === 'Medal');

  constructor() {
    this.store.lateLeagueEventID.use(this.eventID);
    // The form starts as the event is (once it has loaded), and is the staff member's from then on
    let filled: number | null = null;
    effect(() => {
      const event = this.event();
      untracked(() => {
        if (event && event.lateLeagueEventID !== filled) {
          filled = event.lateLeagueEventID;
          this.fill(event);
        }
      });
    });
    // What an event that has started keeps is not the form's to change
    effect(() => {
      const locked = this.locked();
      untracked(() => {
        for (const control of [this.form.controls.metric, this.form.controls.medalID, this.form.controls.startsAt]) {
          if (locked)
            control.disable({ emitEvent: false });
          else
            control.enable({ emitEvent: false });
        }
      });
    });
    // A metric that is not a medal has no medal; 
    this.form.controls.metric.valueChanges.pipe(takeUntilDestroyed()).subscribe(metric => {
      if (metric !== 'Medal')
        this.form.controls.medalID.setValue(null);
    });
  }

  private fill(event: LateLeagueEventDto): void {
    this.form.setValue({
      name: event.name,
      description: event.description ?? '',
      startsAt: toLeagueInput(event.startsAt),
      endsAt: toLeagueInput(event.endsAt),
      metric: event.metric,
      minGames: event.minGames,
      medalID: event.medalID ?? null,
    });
  }

  /** Saves the event and shows its page. */
  save(): void {
    // The button waits for a valid form; a submit before it (Enter in a field) does too
    if (this.form.invalid)
      return;
    const value = this.form.getRawValue();
    this.store.save({
      name: value.name,
      description: value.description || null,
      startsAt: instantOf(value.startsAt, this.event()?.startsAt),
      endsAt: instantOf(value.endsAt, this.event()?.endsAt),
      metric: value.metric,
      minGames: Number(value.minGames),
      medalID: value.metric === 'Medal' && value.medalID !== null ? Number(value.medalID) : null,
    }, event => void this.router.navigate(['/late-league/events', event.lateLeagueEventID]));
  }
}

/**
 * The instant a time field means: the event's own when the field still shows it (a time in the repeated hour at fall back
 * reads back as the first of the two, so converting it again could move it an hour), else the field's league time.
 */
function instantOf(text: string, original: string | undefined): string {
  return original !== undefined && toLeagueInput(original) === text ? original : fromLeagueInput(text);
}
