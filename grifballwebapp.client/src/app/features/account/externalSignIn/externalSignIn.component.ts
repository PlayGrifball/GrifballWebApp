import { ChangeDetectionStrategy, Component, computed, inject, input, OnInit, PLATFORM_ID, signal } from '@angular/core';
import { isPlatformBrowser } from '@angular/common';
import { ExternalLoginsService } from '@api/services/external-logins.service';
import { xboxErrorText } from '@shared/xboxError';
import { AppLog } from '@core/telemetry/appLog';
import { externalSignInUrl } from './externalSignInUrl';

/** The providers a visitor can sign in with (Discord, and Xbox when the server offers it), shared by Login and Register. */
@Component({
  selector: 'app-external-sign-in',
  templateUrl: './externalSignIn.component.html',
  styleUrl: './externalSignIn.component.css',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class ExternalSignInComponent implements OnInit {
  private readonly log = inject(AppLog);
  private readonly isBrowser = isPlatformBrowser(inject(PLATFORM_ID));
  private readonly externalLogins = inject(ExternalLoginsService);

  /** A path on this site to come back to once signed in. */
  readonly followUp = input<string>();
  /** Why an Xbox sign-in failed, as the server's code for it (the browser comes back to Login from Microsoft). */
  readonly xboxError = input<string>();

  /** The server offers "Sign in with Xbox" (it has a Microsoft app for it). */
  readonly xboxOffered = signal(false);
  /** The server has answered which providers it offers (the space for Xbox is kept until then, so nothing moves). */
  readonly providersKnown = signal(false);

  /** Names only the providers the server offers. */
  readonly heading = computed(() => this.xboxOffered() || !this.providersKnown() ? 'Continue with Discord or Xbox' : 'Continue with Discord');
  readonly xboxErrorText = computed(() => xboxErrorText(this.xboxError()));
  readonly discordUrl = computed(() => externalSignInUrl(this.followUp()));
  readonly xboxUrl = computed(() => externalSignInUrl(this.followUp(), 'Xbox'));

  ngOnInit(): void {
    if (!this.isBrowser)
      return;
    this.externalLogins.getExternalProviders().subscribe({
      next: providers => {
        this.xboxOffered.set(providers.some(p => p.name === 'Xbox'));
        this.providersKnown.set(true);
      },
      error: e => {
        this.log.warn('Failed to load the sign-in providers', e);
        this.providersKnown.set(true);
      },
    });
  }
}
