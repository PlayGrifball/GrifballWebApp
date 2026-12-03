import { HttpErrorResponse } from '@angular/common/http';
import { isPlatformBrowser } from '@angular/common';
import { ChangeDetectionStrategy, Component, OnInit, PLATFORM_ID, inject, input, signal } from '@angular/core';
import { MatButtonModule } from '@angular/material/button';
import type { XboxVerificationDto } from '@api/models';
import { ExternalLoginsService } from '@api/services/external-logins.service';
import { liveReload } from '@core/live/liveReload';
import { LiveTopics } from '@core/live/liveTopics';
import { AppLog } from '@core/telemetry/appLog';
import { errorText } from '@shared/errorText';
import { BROWSER_NAVIGATE } from '@shared/linkedAccounts/linkedAccounts.store';

/**
 * On your own profile: the prompt to add your gamertag from your Xbox account (signing in with Xbox, or the one connected to
 * your Discord), while you have none and this server offers a way.
 */
@Component({
  selector: 'app-xbox-verification',
  imports: [MatButtonModule],
  templateUrl: './xboxVerification.component.html',
  styleUrl: './xboxVerification.component.scss',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class XboxVerificationComponent implements OnInit {
  private readonly externalLogins = inject(ExternalLoginsService);
  private readonly navigate = inject(BROWSER_NAVIGATE);
  private readonly log = inject(AppLog);
  private readonly isBrowser = isPlatformBrowser(inject(PLATFORM_ID));

  /** You: whose changes reload it. */
  readonly userID = input.required<number>();
  /** Says the gamertag they have, where the page has nothing else that does (the verify page; the profile shows it itself). */
  readonly showsGamertag = input(false);

  private readonly _status = signal<XboxVerificationDto | null>(null);
  readonly status = this._status.asReadonly();
  private readonly _busy = signal(false);
  readonly busy = this._busy.asReadonly();
  private readonly _message = signal<string | null>(null);
  readonly message = this._message.asReadonly();

  constructor() {
    // Given a gamertag by the link the page just finished, or in another tab
    liveReload(() => [LiveTopics.player(this.userID())], () => this.reload());
  }

  ngOnInit(): void {
    // The browser's cookie says who you are: the server draws nothing
    if (this.isBrowser)
      this.reload();
  }

  /** Off to Xbox to link it: the account becomes yours. */
  verify(): void {
    this.leaveFor('Xbox', undefined, 'Failed to start Xbox sign-in');
  }

  /** Off to Discord, which shares its Xbox connection with the site when asked; the verify page finishes it. */
  verifyWithDiscord(): void {
    this.leaveFor('Discord', 'verify', 'Failed to start Discord sign-in');
  }

  private leaveFor(provider: string, purpose: string | undefined, failure: string): void {
    this._busy.set(true);
    this.externalLogins.startExternalLoginLink({ provider, purpose }).subscribe({
      next: r => this.navigate('/api/external-logins/link?provider=' + provider + '&token=' + encodeURIComponent(r.token)),
      error: (e: HttpErrorResponse) => {
        this._busy.set(false);
        this._message.set(errorText(e, failure));
      },
    });
  }

  /** Asks the server again: a gamertag given on this page (the Discord way) is shown without waiting for a live change. */
  reload(): void {
    this.externalLogins.getMyXboxVerification().subscribe({
      next: r => this._status.set(r),
      error: e => this.log.warn('Failed to load the Xbox verification', e),
    });
  }
}
