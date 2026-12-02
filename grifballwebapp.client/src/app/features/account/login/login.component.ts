import { Component, input, OnInit, ChangeDetectionStrategy, PLATFORM_ID, computed, inject, signal } from '@angular/core';
import { isPlatformBrowser } from '@angular/common';
import { MatInputModule } from '@angular/material/input';
import { MatFormFieldModule } from '@angular/material/form-field';
import { FormsModule } from '@angular/forms';
import { MatIconModule } from '@angular/material/icon';
import { MatButtonModule } from '@angular/material/button';
import type { LoginDto } from '@api/models';
import { ExternalLoginsService } from '@api/services/external-logins.service';
import { RouterLink } from '@angular/router';
import { ErrorMessageComponent } from '@shared/validation/errorMessage.component';
import { AccountService, appRelativePath } from '@core/auth/account.service';
import { MatCardModule } from '@angular/material/card';
import { AppLog } from '@core/telemetry/appLog';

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
        MatCardModule
    ],
    templateUrl: './login.component.html',
    styleUrl: './login.component.css',
    changeDetection: ChangeDetectionStrategy.OnPush
})
export class LoginComponent implements OnInit {
  private readonly log = inject(AppLog);
  accountService = inject(AccountService);
  private readonly isBrowser = isPlatformBrowser(inject(PLATFORM_ID));
  private readonly externalLogins = inject(ExternalLoginsService);

  /** The server offers "Sign in with Xbox" (it has a Microsoft app for it). */
  readonly xboxOffered = signal(false);

  hide = true;

  model: LoginDto = { } as LoginDto;

  callback = input<string>();
  followUp = input<string>();
  /** Why an Xbox sign-in failed, as the server's code for it (the browser comes back here from Microsoft). */
  xboxError = input<string>();

  /** What that code means to the person. */
  readonly xboxErrorText = computed(() => {
    switch (this.xboxError()) {
      case undefined: case '': return null;
      case 'noProfile': return 'That Microsoft account has no Xbox profile. Sign in with the account you play on.';
      case 'child': return 'That Xbox account is a child account, which needs an adult\'s consent in its Microsoft family settings.';
      default: return 'Xbox sign-in didn\'t finish. Try again.';
    }
  });

  /** Discord's sign-in, through the API, coming back to the follow-up if it is a path on this site. */
  readonly discordUrl = computed(() => {
    const followUp = appRelativePath(this.followUp());
    return followUp === null ? '/api/identity/external-login' : '/api/identity/external-login?followUp=' + encodeURIComponent(followUp);
  });

  /** Xbox's sign-in, the same way. */
  readonly xboxUrl = computed(() => {
    const url = this.discordUrl();
    return url + (url.includes('?') ? '&' : '?') + 'provider=Xbox';
  });

  ngOnInit(): void {
    // Signing in sets the browser's cookie, and leaving for Discord needs the window: the server only draws the form.
    if (!this.isBrowser)
      return;
    if (this.callback() === 'true') {
      // We are returning from a login, validate that it worked
      this.log.info('Sign-in: back from the external login');
      this.accountService.loginExternal(this.followUp());
    } else { // Just loading the page... still check for a follow-up
      this.externalLogins.getExternalProviders().subscribe({
        next: providers => this.xboxOffered.set(providers.some(p => p.name === 'Xbox')),
        error: e => this.log.warn('Failed to load the sign-in providers', e),
      });
      if (appRelativePath(this.followUp()) !== null) {
        // Once the API has said whether this browser is signed in
        this.accountService.whenKnown().subscribe(() => {
          if (this.accountService.isLoggedIn()) {
            // Go right to the follow-up
            this.log.info('Sign-in: already signed in, going to the follow-up');
            this.accountService.goToFollowUp(this.followUp());
          } else {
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

  onSubmit() {
    this.accountService.login(this.model, this.followUp());
  }
}
