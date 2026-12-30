import { ChangeDetectionStrategy, Component, inject, input, model } from '@angular/core';
import { ControlContainer, FormsModule } from '@angular/forms';
import { MatCheckboxModule } from '@angular/material/checkbox';
import { MatFormFieldModule } from '@angular/material/form-field';
import { MatInputModule } from '@angular/material/input';
import type { SignupBodyDto } from '@api/models';
import { ErrorMessageComponent } from '@shared/validation/errorMessage.component';
import { AvailabilityTableComponent } from '../availabilityTable/availabilityTable.component';

/**
 * What a signup asks for: whether the player will captain, the team name and help drafting, and the times they can
 * play. The signup form (the player's own) and the staff's form (a player's, added or corrected) both show it. Its
 * fields join the form around it, so that form's validity covers them.
 */
@Component({
  selector: 'app-signup-fields',
  imports: [
    FormsModule,
    MatInputModule,
    MatFormFieldModule,
    ErrorMessageComponent,
    MatCheckboxModule,
    AvailabilityTableComponent,
  ],
  templateUrl: './signupFields.component.html',
  styleUrl: './signupFields.component.scss',
  changeDetection: ChangeDetectionStrategy.OnPush,
  // The fields are controls of the form this sits in, not of a form of their own
  viewProviders: [{ provide: ControlContainer, useFactory: () => inject(ControlContainer, { skipSelf: true }) }],
})
export class SignupFieldsComponent {
  /** The longest team name the server takes (Team.TeamNameMaxLength): a longer one is refused, not cut. */
  readonly teamNameMaxLength = 30;
  /** The signup as edited: every edit (a field or the availability table) replaces it rather than mutating it. */
  readonly value = model.required<SignupBodyDto>();
  /** Whether a captain must give a team name: the player's own form asks it; staff correcting someone else's signup needn't (the draft falls back to "<name>'s Team"). */
  readonly teamNameRequired = input(true);

  patch(changes: Partial<SignupBodyDto>): void {
    this.value.update(value => ({ ...value, ...changes }));
  }
}
