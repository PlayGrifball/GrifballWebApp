import { inject } from '@angular/core';
import type { CanActivateFn } from '@angular/router';
import { map } from 'rxjs';
import { AccountService } from './account.service';

/** Whoever writes the blog: the Writer role, commissioners and sysadmins (the blog API's role check). Waits until the API has said
 * who is signed in (the session is a cookie the app cannot read). */
export const isBlogWriterGuard: CanActivateFn = () => {
  const accountService = inject(AccountService);
  return accountService.whenKnown().pipe(map(() => accountService.isBlogWriter()));
};
