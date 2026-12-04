import { HttpErrorResponse } from '@angular/common/http';
import { inject, Injectable, InjectionToken, signal } from '@angular/core';
import type { ExternalLoginDto, ExternalProviderDto, LinkedLoginsDto } from '@api/models';
import { ExternalLoginsService } from '@api/services/external-logins.service';
import { finalize, Observable } from 'rxjs';
import { errorText } from '../errorText';
import { StoreInput } from '../storeInput';

/** The server's offer to merge the account a link was refused for into this one. */
export interface MergeOffer {
  token: string;
  account: string;
}

/** Full-page navigation, swapped out in tests. */
export const BROWSER_NAVIGATE = new InjectionToken<(url: string) => void>('BROWSER_NAVIGATE', {
  providedIn: 'root',
  factory: () => (url: string) => window.location.assign(url),
});

/**
 * A user's external logins: the signed-in user's own (null), or another user's for a sysadmin; linking one (off to
 * the provider and back), and unlinking or removing one. One per panel (the component provides it).
 */
@Injectable()
export class LinkedAccountsStore {
  private readonly externalLogins = inject(ExternalLoginsService);
  private readonly navigate = inject(BROWSER_NAVIGATE);

  /** Whose logins (null: the signed-in user's own): the component's input. */
  readonly userID = new StoreInput<number | null>();

  private readonly _data = signal<LinkedLoginsDto | undefined>(undefined);
  readonly data = this._data.asReadonly();
  /** The list has been answered (or failed): until then, and with no list to show, a skeleton holds its place. */
  private readonly _answered = signal(false);
  readonly answered = this._answered.asReadonly();
  private readonly _message = signal<string | null>(null);
  readonly message = this._message.asReadonly();
  private readonly _mergeOffer = signal<MergeOffer | null>(null);
  readonly mergeOffer = this._mergeOffer.asReadonly();
  private readonly _busy = signal(false);
  readonly busy = this._busy.asReadonly();

  /** The logins; nothing until the component has said whose (never the signed-in user's by default). */
  load(): void {
    const id = this.userID.value();
    if (id === undefined)
      return;
    const call = id === null ? this.externalLogins.getMyExternalLogins() : this.externalLogins.getUserExternalLogins({ userID: id });
    call.pipe(finalize(() => this._answered.set(true))).subscribe({
      next: r => this._data.set({ ...r, providers: r.providers ?? [] }),
      error: (e: HttpErrorResponse) => this._message.set(errorText(e, 'Failed to load linked accounts')),
    });
  }

  /** Shows a message with the list: something that happened on the way here. */
  say(message: string): void {
    this._message.set(message);
  }

  /** Off to the provider to link a login, with a token the server gives for it. */
  link(provider: ExternalProviderDto): void {
    this._busy.set(true);
    this.externalLogins.startExternalLoginLink({ provider: provider.name }).subscribe({
      next: r => this.navigate('/api/external-logins/link?provider=' + encodeURIComponent(provider.name) + '&token=' + encodeURIComponent(r.token)),
      error: (e: HttpErrorResponse) => {
        this._busy.set(false);
        this._message.set(errorText(e, 'Failed to link ' + provider.displayName));
      },
    });
  }

  unlink(login: ExternalLoginDto): void {
    const id = this.userID.value();
    if (id === undefined)
      return;
    const body = { loginProvider: login.loginProvider, providerKey: login.providerKey };
    const call = id === null ? this.externalLogins.unlinkExternalLogin({ body }) : this.externalLogins.removeUserExternalLogin({ userID: id, body });
    this._busy.set(true);
    call.subscribe({
      next: () => {
        this._busy.set(false);
        this._message.set('Unlinked ' + login.providerDisplayName);
        this.load();
      },
      error: (e: HttpErrorResponse) => {
        this._busy.set(false);
        this._message.set(errorText(e, 'Failed to unlink ' + login.providerDisplayName));
      },
    });
  }

  /** Back from the provider: adds the login it returned to this account, then loads the list. */
  finishLink(): void {
    this.externalLogins.externalLoginLinkCallback().subscribe({
      next: r => {
        this._message.set('Linked ' + r.providerDisplayName);
        this.load();
      },
      error: (e: HttpErrorResponse) => {
        this._message.set(errorText(e, 'Failed to link the account'));
        this._mergeOffer.set(mergeOfferOf(e));
        this.load();
      },
    });
  }

  /** Makes one of the logins the main Xbox or Discord account (your own, or the user's for a sysadmin), then loads the list. */
  makeMain(login: ExternalLoginDto): void {
    const id = this.userID.value();
    if (id === undefined)
      return;
    const body = { loginProvider: login.loginProvider, providerKey: login.providerKey };
    const call = id === null ? this.externalLogins.setMyMainLogin({ body }) : this.externalLogins.setUserMainLogin({ userID: id, body });
    this.change(call, login.providerDisplayName + ' ' + login.providerKey + ' is now the main ' + login.providerDisplayName + ' account', 'Failed to change the main account');
  }

  /** A sysadmin gives the user a login by its Xbox XUID or Discord user ID, the main one when asked, then loads the list;
   * `added` runs once it is. */
  add(loginProvider: string, providerKey: string, main: boolean, added?: () => void): void {
    const id = this.userID.value();
    if (id === undefined || id === null)
      return;
    this.change(this.externalLogins.addUserExternalLogin({ userID: id, body: { loginProvider, providerKey, main } }),
      'Added the ' + loginProvider + ' login', 'Failed to add the login', added);
  }

  private change(call: Observable<unknown>, done: string, failed: string, succeeded?: () => void): void {
    this._busy.set(true);
    call.subscribe({
      next: () => {
        this._busy.set(false);
        this._message.set(done);
        succeeded?.();
        this.load();
      },
      error: (e: HttpErrorResponse) => {
        this._busy.set(false);
        this._message.set(errorText(e, failed));
      },
    });
  }

  /** Merges the offered account into this one, then loads the list. */
  merge(): void {
    const offer = this._mergeOffer();
    if (!offer)
      return;
    this._busy.set(true);
    this.externalLogins.mergeMyAccounts({ body: { token: offer.token } }).subscribe({
      next: () => {
        this._busy.set(false);
        this._mergeOffer.set(null);
        this._message.set('Merged ' + offer.account + ' into this account');
        this.load();
      },
      error: (e: HttpErrorResponse) => {
        this._busy.set(false);
        this._mergeOffer.set(null);
        this._message.set(errorText(e, 'Failed to merge the accounts'));
        this.load();
      },
    });
  }

  declineMerge(): void {
    this._mergeOffer.set(null);
    this._message.set('The accounts were left as they are');
  }
}

/**
 * The offer to merge that a refused link carries, if any: the problem's `mergeToken` and `mergeAccount`. A call that reads
 * its answer as text (one with no body to read when it works) leaves the problem as its JSON text.
 */
export function mergeOfferOf(e: HttpErrorResponse): MergeOffer | null {
  let body: unknown = e.error;
  if (typeof body === 'string') {
    try {
      body = JSON.parse(body);
    } catch {
      return null;
    }
  }
  const problem = body as { mergeToken?: unknown, mergeAccount?: unknown } | null;
  return typeof problem?.mergeToken === 'string' && typeof problem.mergeAccount === 'string' ? { token: problem.mergeToken, account: problem.mergeAccount } : null;
}
