import { Component, input, OnInit, ChangeDetectionStrategy, PLATFORM_ID, computed, inject, linkedSignal, viewChild, ElementRef, Injector, afterNextRender } from '@angular/core';
import { isPlatformBrowser } from '@angular/common';
import { MatInputModule } from '@angular/material/input';
import { MatFormFieldModule } from '@angular/material/form-field';
import { FormsModule } from '@angular/forms';
import { MatIconModule } from '@angular/material/icon';
import { MatButtonModule } from '@angular/material/button';
import type { LoginDto } from '@api/models';
import { RouterLink } from '@angular/router';
import { ErrorMessageComponent } from '@shared/validation/errorMessage.component';
import { AccountService, appRelativePath } from '@core/auth/account.service';
import { MatCardModule } from '@angular/material/card';
import { AppLog } from '@core/telemetry/appLog';
import { ExternalSignInComponent } from '../externalSignIn/externalSignIn.component';
import { externalSignInUrl } from '../externalSignIn/externalSignInUrl';

@Component({
    selector: 'app-login',
    imports: [
        MatInputModule,
        MatFormFieldModule,
        FormsModule,
        MatIconModule,
        MatButtonModule,
        RouterLink,
        ErrorMessageComponent,
        MatCardModule,
        ExternalSignInComponent
    ],
    templateUrl: './login.component.html',
    styleUrl: './login.component.css',
    changeDetection: ChangeDetectionStrategy.OnPush
})
export class LoginComponent implements OnInit {
  private readonly log = inject(AppLog);
  accountService = inject(AccountService);
  private readonly isBrowser = isPlatformBrowser(inject(PLATFORM_ID));

  private readonly injector = inject(Injector);
  private readonly username = viewChild<ElementRef<HTMLInputElement>>('usernameInput');

  hide = true;

  model: LoginDto = { } as LoginDto;

  callback = input<string>();
  followUp = input<string>();
  /** `password` when the visitor chose the form (from Register): no trip to Discord for a follow-up. */
  method = input<string>();
  /** Why an Xbox sign-in failed, as the server's code for it (the browser comes back here from Microsoft). */
  xboxError = input<string>();

  /** The username and password form: shut until asked for, open from the start for `?method=password`; it stays open after a failed sign-in. */
  readonly formOpen = linkedSignal(() => this.method() === 'password');

  /** Discord's sign-in, through the API, coming back to the follow-up if it is a path on this site. */
  readonly discordUrl = computed(() => externalSignInUrl(this.followUp()));

  /** Register's query: the follow-up, to come back to once signed in, and its form (the visitor is on the password side). */
  readonly registerQuery = computed(() => appRelativePath(this.followUp()) === null ? { method: 'password' } : { followUp: this.followUp(), method: 'password' });

  ngOnInit(): void {
    // Signing in sets the browser's cookie, and leaving for Discord needs the window: the server only draws the form.
    if (!this.isBrowser)
      return;
    if (this.callback() === 'true') {
      // We are returning from a login, validate that it worked
      this.log.info('Sign-in: back from the external login');
      this.accountService.loginExternal(this.followUp());
    } else { // Just loading the page... still check for a follow-up
      if (appRelativePath(this.followUp()) !== null) {
        // Once the API has said whether this browser is signed in
        this.accountService.whenKnown().subscribe(() => {
          if (this.accountService.isLoggedIn()) {
            // Go right to the follow-up
            this.log.info('Sign-in: already signed in, going to the follow-up');
            this.accountService.goToFollowUp(this.followUp());
          } else if (this.method() !== 'password') {
            this.log.info('Sign-in: not signed in, signing in before the follow-up');
            this.leaveFor(this.discordUrl());
          }
        });
      }
    }
  }

  /** Leaves the app for `url` (Discord's sign-in, through the API). */
  protected leaveFor(url: string): void {
    window.location.href = url;
  }

  toggleForm(): void {
    const open = !this.formOpen();
    this.formOpen.set(open);
    if (open)
      afterNextRender(() => this.username()?.nativeElement.focus(), { injector: this.injector });
  }

  onSubmit() {
    this.accountService.login(this.model, this.followUp());
  }
}
