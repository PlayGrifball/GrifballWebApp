import { isPlatformBrowser } from '@angular/common';
import { ChangeDetectionStrategy, Component, OnInit, PLATFORM_ID, computed, inject } from '@angular/core';
import { Router, RouterLink } from '@angular/router';
import { AccountService } from '@core/auth/account.service';
import { XboxVerificationComponent } from '../profile/xboxVerification/xboxVerification.component';

/**
 * Where a player proves their gamertag: the Discord bot's /verify and its Verify Gamertag button come here. Gamertags
 * aren't typed. Signed out, it goes to sign-in first and comes back.
 */
@Component({
  selector: 'app-verify',
  imports: [RouterLink, XboxVerificationComponent],
  templateUrl: './verify.component.html',
  styleUrl: './verify.component.scss',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class VerifyComponent implements OnInit {
  private readonly account = inject(AccountService);
  private readonly router = inject(Router);
  private readonly isBrowser = isPlatformBrowser(inject(PLATFORM_ID));

  readonly personID = computed(() => this.account.personID());

  ngOnInit(): void {
    // The browser's cookie says who you are: the server draws only the page
    if (!this.isBrowser)
      return;
    this.account.whenKnown().subscribe(() => {
      if (!this.account.isLoggedIn())
        void this.router.navigate(['/login'], { queryParams: { followUp: '/verify' } });
    });
  }
}
