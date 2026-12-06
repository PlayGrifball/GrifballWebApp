import { ChangeDetectionStrategy, Component, OnInit, PLATFORM_ID, computed, inject, input } from '@angular/core';
import { Location, isPlatformBrowser } from '@angular/common';
import { ActivatedRoute } from '@angular/router';
import { MatButtonModule } from '@angular/material/button';
import { MatCheckboxModule } from '@angular/material/checkbox';
import { MatFormFieldModule } from '@angular/material/form-field';
import { MatSelectModule } from '@angular/material/select';
import { NonNullableFormBuilder, ReactiveFormsModule } from '@angular/forms';
import { toSignal } from '@angular/core/rxjs-interop';
import type { ExternalLoginDto, ExternalProviderDto, LinkedLoginsDto } from '@api/models';
import { LinkedAccountsStore } from './linkedAccounts.store';
import { SkeletonComponent } from '../skeleton/skeleton.component';
import { xboxErrorText } from '../xboxError';

export type ExternalLogin = ExternalLoginDto;
export type ExternalProvider = ExternalProviderDto;
export type LinkedLogins = LinkedLoginsDto;

/**
 * External logins (e.g. Discord) of the signed-in user, who can link and unlink them,
 * or, given a userID, of that user for a sysadmin, who can remove any of them.
 * Your own login is never removable when it is your only way to sign in.
 */
@Component({
  selector: 'app-linked-accounts',
  imports: [MatButtonModule, MatCheckboxModule, MatFormFieldModule, MatSelectModule, ReactiveFormsModule, SkeletonComponent],
  templateUrl: './linkedAccounts.component.html',
  styleUrl: './linkedAccounts.component.scss',
  changeDetection: ChangeDetectionStrategy.OnPush,
  providers: [LinkedAccountsStore],
})
export class LinkedAccountsComponent implements OnInit {
  private readonly store = inject(LinkedAccountsStore);
  private route = inject(ActivatedRoute);
  private location = inject(Location);
  private readonly isBrowser = isPlatformBrowser(inject(PLATFORM_ID));

  /** Set for a sysadmin managing another user; unset for the signed-in user's own accounts. */
  userID = input<number>();

  readonly data = this.store.data;
  readonly answered = this.store.answered;
  readonly message = this.store.message;
  readonly busy = this.store.busy;
  readonly mergeOffer = this.store.mergeOffer;
  readonly canUnlink = computed(() => {
    const d = this.data();
    // A sysadmin may take even someone's last way to sign in; you can't take your own
    return !!d && (this.userID() !== undefined || d.hasPassword || d.logins.length > 1);
  });

  constructor() {
    this.store.userID.use(computed(() => this.userID() ?? null));
  }

  ngOnInit(): void {
    if (this.userID() === undefined && this.route.snapshot.queryParamMap.get('linkCallback') === 'true') {
      // Only in the browser: on the server the link would be added there (its cookies never reaching the
      // browser) and then again by the browser. The server draws the list empty; the browser fills it.
      if (this.isBrowser) {
        // Back from the provider: the query parameter goes, and the login it returned is added
        this.location.replaceState(this.location.path().split('?')[0]);
        this.store.finishLink();
      }
    } else {
      this.sayWhyAnXboxLinkFailed();
      this.store.load();
    }
  }

  /** A link to Xbox that failed comes back to your profile saying why; the query parameter goes. */
  private sayWhyAnXboxLinkFailed(): void {
    const why = this.userID() === undefined ? xboxErrorText(this.route.snapshot.queryParamMap.get('xboxError')) : null;
    if (why === null || !this.isBrowser)
      return;
    this.location.replaceState(this.location.path().split('?')[0]);
    this.store.say(why);
  }

  link(provider: ExternalProvider): void {
    this.store.link(provider);
  }

  unlink(login: ExternalLogin): void {
    this.store.unlink(login);
  }

  makeMain(login: ExternalLogin): void {
    this.store.makeMain(login);
  }

  /** The sysadmin's form: which provider, the account's ID, and whether it becomes the main one. */
  readonly addForm = inject(NonNullableFormBuilder).group({ provider: 'Xbox', key: '', main: true });
  private readonly addKey = toSignal(this.addForm.controls.key.valueChanges, { initialValue: '' });
  readonly addHasKey = computed(() => this.addKey().trim() !== '');

  add(): void {
    const { provider, key, main } = this.addForm.getRawValue();
    if (!key.trim())
      return;
    // The typed ID stays when it is refused, to be put right
    this.store.add(provider, key.trim(), main, () => this.addForm.controls.key.reset());
  }

  merge(): void {
    this.store.merge();
  }

  declineMerge(): void {
    this.store.declineMerge();
  }
}
