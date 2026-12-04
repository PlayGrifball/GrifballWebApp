import { isPlatformBrowser } from '@angular/common';
import { HttpErrorResponse } from '@angular/common/http';
import { Location } from '@angular/common';
import { ChangeDetectionStrategy, Component, OnInit, PLATFORM_ID, computed, inject, signal, viewChild } from '@angular/core';
import { ActivatedRoute, Router, RouterLink } from '@angular/router';
import { MatButtonModule } from '@angular/material/button';
import { ExternalLoginsService } from '@api/services/external-logins.service';
import { errorText } from '@shared/errorText';
import { mergeOfferOf } from '@shared/linkedAccounts/linkedAccounts.store';
import { AccountService } from '@core/auth/account.service';
import { XboxVerificationComponent } from '../profile/xboxVerification/xboxVerification.component';

/**
 * Where a player proves their gamertag: the Discord bot's /verify and its Verify Gamertag button come here. Gamertags
 * aren't typed. Signed out, it goes to sign-in first and comes back.
 */
@Component({
  selector: 'app-verify',
  imports: [RouterLink, MatButtonModule, XboxVerificationComponent],
  templateUrl: './verify.component.html',
  styleUrl: './verify.component.scss',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class VerifyComponent implements OnInit {
  private readonly account = inject(AccountService);
  private readonly router = inject(Router);
  private readonly isBrowser = isPlatformBrowser(inject(PLATFORM_ID));
  private readonly route = inject(ActivatedRoute);
  private readonly location = inject(Location);
  private readonly externalLogins = inject(ExternalLoginsService);

  readonly personID = computed(() => this.account.personID());
  private readonly prompt = viewChild(XboxVerificationComponent);
  private readonly _message = signal<string | null>(null);
  readonly message = this._message.asReadonly();
  /** The Discord account was another account's: the offer to merge it into this one. */
  private readonly _offer = signal<{ token: string, account: string } | null>(null);
  readonly offer = this._offer.asReadonly();
  private readonly _busy = signal(false);
  readonly busy = this._busy.asReadonly();

  ngOnInit(): void {
    // The browser's cookie says who you are: the server draws only the page
    if (!this.isBrowser)
      return;
    this.account.whenKnown().subscribe(() => {
      if (!this.account.isLoggedIn())
        void this.router.navigate(['/login'], { queryParams: { followUp: '/verify' } });
      else if (this.route.snapshot.queryParamMap.get('discordCallback') === 'true')
        this.finishDiscord();
    });
  }

  /** Back from Discord: it proves the Xbox account connected to the Discord account that signed in. */
  private finishDiscord(): void {
    this.location.replaceState('/verify');
    this.externalLogins.verifyMyXboxWithDiscord().subscribe({
      next: () => {
        this._message.set('Your gamertag is set from the Xbox account connected to your Discord.');
        // Its status was asked for as the page opened, before this: ask again
        this.prompt()?.reload();
      },
      error: (e: HttpErrorResponse) => {
        this._offer.set(mergeOfferOf(e));
        this._message.set(errorText(e, 'Failed to verify with Discord'));
      },
    });
  }

  /** Merges the other account that has this Discord into yours; the prompt then shows what that left to do. */
  merge(): void {
    const offer = this._offer();
    if (!offer)
      return;
    this._busy.set(true);
    this.externalLogins.mergeMyAccounts({ body: { token: offer.token } }).subscribe({
      next: () => {
        this._busy.set(false);
        this._offer.set(null);
        this._message.set('Merged ' + offer.account + ' into this account. If you still have no gamertag, verify with Discord again.');
        this.prompt()?.reload();
      },
      error: (e: HttpErrorResponse) => {
        this._busy.set(false);
        this._offer.set(null);
        this._message.set(errorText(e, 'Failed to merge the accounts'));
      },
    });
  }

  declineMerge(): void {
    this._offer.set(null);
    this._message.set('The accounts were left as they are.');
  }
}
