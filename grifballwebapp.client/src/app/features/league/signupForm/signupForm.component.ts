import { Component, ChangeDetectionStrategy, computed, inject, input, linkedSignal, numberAttribute, viewChild, signal } from '@angular/core';
import { ProfilePictureComponent } from '@shared/profilePicture/profilePicture.component';
import { DatePipe } from '@angular/common';
import { FormsModule, NgForm } from '@angular/forms';
import { MatButtonModule } from '@angular/material/button';
import { RouterLink } from '@angular/router';
import { SignupFieldsComponent } from './signupFields/signupFields.component';
import { AccountService } from '@core/auth/account.service';
import { eventTitles, isUnderWay } from '@shared/seasonEvents';
import { SkeletonComponent } from '@shared/skeleton/skeleton.component';
import { SignupFormStore } from './signupForm.store';

@Component({
    selector: 'app-signup-form',
    imports: [
        ProfilePictureComponent,
        FormsModule,
        MatButtonModule,
        SignupFieldsComponent,
        RouterLink,
        DatePipe,
        SkeletonComponent,
    ],
    templateUrl: './signupForm.component.html',
    styleUrl: './signupForm.component.scss',
    changeDetection: ChangeDetectionStrategy.OnPush,
    providers: [SignupFormStore],
})
export class SignupFormComponent {
  private readonly store = inject(SignupFormStore);
  accountService = inject(AccountService);

  readonly eventTitles = eventTitles;
  /** The :seasonID of the route. Angular keeps this page when only it changes, so a new one loads the form for that
   * season in place of the one shown. */
  readonly seasonID = input.required({ transform: (value: unknown) => numberAttribute(value, 0) });
  readonly seasonName = this.store.seasonName;
  /** When the page was opened. */
  readonly now = signal(Date.now());
  private readonly events = this.store.events;
  /** This season's signups, draft and regular season, in order, marking the one under way. */
  readonly timeline = computed(() => this.events()
    .filter(e => e.seasonID === this.seasonID())
    .sort((a, b) => Date.parse(a.start) - Date.parse(b.start))
    .map(e => ({ ...e, active: isUnderWay(e, this.now()) })));


  readonly signupForm = viewChild.required<NgForm>('signupForm');
  /** The form: the season's signup as it loads (empty until then); edits replace it. */
  readonly model = linkedSignal(() => this.store.signup());
  /** The signup and its timeslots are in (or failed to load): the form is shown then, in one go,
   * so the availability table does not push the rest of the page down as it arrives. */
  readonly loaded = this.store.loaded;
  /** Staff withdrew them and chose that they can't sign up again this season: the page says so (with the reason, if staff gave one) in place of the form. */
  readonly cannotSignUpAgain = computed(() => this.store.status()?.cannotSignUpAgain === true);
  readonly staffReason = computed(() => this.store.status()?.reason ?? null);

  constructor() {
    this.store.seasonID.use(this.seasonID);
  }

  onSubmit() {
    if (!this.signupForm().valid) {
      return;
    }

    // The signed-in player's own signup, for this page's season
    this.store.submit(this.seasonID(), this.model());
  }
}
