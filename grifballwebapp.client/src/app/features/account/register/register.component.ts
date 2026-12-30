import { Component, computed, input, viewChild, ChangeDetectionStrategy, inject, OnInit, PLATFORM_ID, linkedSignal, ElementRef, Injector, afterNextRender } from '@angular/core';
import { isPlatformBrowser } from '@angular/common';
import { FormsModule, NgForm } from '@angular/forms';
import { MatButtonModule } from '@angular/material/button';
import { MatFormFieldModule } from '@angular/material/form-field';
import { MatIconModule } from '@angular/material/icon';
import { MatInputModule } from '@angular/material/input';
import { Router, RouterLink } from '@angular/router';
import { RegisterFormModel } from './registerFormModel';
import { ErrorMessageComponent } from '@shared/validation/errorMessage.component';
import { RegexMatchValidValidatorDirective } from '@shared/validation/directives/regexMatchValidValidatorDirective.directive';
import { MatchFieldsValidatorDirective } from '@shared/validation/directives/matchFieldsValidator.directive';
import { MatSnackBar } from '@angular/material/snack-bar';
import { AccountService, appRelativePath } from '@core/auth/account.service';
import { HttpErrorResponse } from '@angular/common/http';
import { errorText } from '@shared/errorText';
import { AppLog } from '@core/telemetry/appLog';
import { ExternalSignInComponent } from '../externalSignIn/externalSignIn.component';

@Component({
    selector: 'app-register',
    imports: [
        MatInputModule,
        MatFormFieldModule,
        FormsModule,
        MatIconModule,
        MatButtonModule,
        RouterLink,
        ErrorMessageComponent,
        RegexMatchValidValidatorDirective,
        MatchFieldsValidatorDirective,
        ExternalSignInComponent
    ],
    templateUrl: './register.component.html',
    styleUrl: './register.component.scss',
    changeDetection: ChangeDetectionStrategy.OnPush
})
export class RegisterComponent implements OnInit {
  private readonly log = inject(AppLog);
  private apiClient = inject(AccountService);
  private snackBar = inject(MatSnackBar);
  private readonly router = inject(Router);

  /** A path on this site to go to once signed in through a provider, as on Login. */
  readonly followUp = input<string>();
  /** `password` opens the registration form from the start. */
  readonly method = input<string>();

  /** The registration form: shut until asked for. */
  readonly formOpen = linkedSignal(() => this.method() === 'password');
  private readonly injector = inject(Injector);
  private readonly username = viewChild<ElementRef<HTMLInputElement>>('usernameInput');

  private readonly isBrowser = isPlatformBrowser(inject(PLATFORM_ID));

  /** Login's query: the follow-up, and the password form instead of the trip to Discord that a follow-up alone makes. */
  readonly loginQuery = computed(() => appRelativePath(this.followUp()) === null ? { method: 'password' } : { followUp: this.followUp(), method: 'password' });

  readonly registerForm = viewChild<NgForm>('registerForm');
  
  hidePassword = true;
  hideConfirmPassword = true;

  regex: string = String.raw`^(?=.*?[A-Z])(?=.*?[a-z])(?=.*?[0-9])(?=.*?[#?!@$%^&*-]).{12,}$`;
  regexErrorMessage: string = "Minimum 12 characters, uppercase letter, lowercase letter, number and special character #?!@$%^&*-";

  model: RegisterFormModel = {} as RegisterFormModel

  ngOnInit(): void {
    // Someone already signed in has no use for this page: on to the follow-up, as Login does
    if (!this.isBrowser || appRelativePath(this.followUp()) === null)
      return;
    this.apiClient.whenKnown().subscribe(() => {
      if (this.apiClient.isLoggedIn())
        this.apiClient.goToFollowUp(this.followUp());
    });
  }

  toggleForm(): void {
    const open = !this.formOpen();
    this.formOpen.set(open);
    if (open)
      afterNextRender(() => this.username()?.nativeElement.focus(), { injector: this.injector });
  }

  onSubmit() {
    const registerForm = this.registerForm();
    if (!registerForm) {
      return;
    }
    if (!registerForm.valid) {
      return;
    }

    this.apiClient.register(this.model).subscribe(
      {
        error: (e: HttpErrorResponse) => {
          this.log.error('Registration failed', e);
          this.snackBar.open(`Registration failed: ${errorText(e, 'the server refused it')}`, "Close");
        },
        next: () => {
          this.snackBar.open("Registration Success", "Close");
          // On to signing in with it: Login's form, with the follow-up
          void this.router.navigate(['/login'], { queryParams: this.loginQuery() });
        },
      });
  }
}
