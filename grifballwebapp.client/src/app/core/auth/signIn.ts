import { Injectable, inject } from '@angular/core';
import { toSignal } from '@angular/core/rxjs-interop';
import { NavigationEnd, Router, type CanActivateFn, type Params, type UrlTree } from '@angular/router';
import { filter, map } from 'rxjs';
import { AccountService, appRelativePath } from './account.service';

/** The pages for signing in, which are never somewhere to come back to. */
const SIGN_IN_PAGES = ['/login', '/register', '/reset-password'];

/** The page to come back to after signing in: `url` (query and fragment kept), or null for the home page (the default), a
 * page for signing in itself, or anything off this site. */
export function followUpOf(url: string | null | undefined): string | null {
  const path = appRelativePath(url);
  if (path === null)
    return null;
  const where = path.split(/[?#]/)[0];
  if (where === '/' || SIGN_IN_PAGES.includes(where))
    return null;
  return path;
}

/** Login's query for a visitor on `url`: the follow-up, if there is one to come back to. */
export function loginQueryFor(url: string | null | undefined): Params {
  const followUp = followUpOf(url);
  return followUp === null ? {} : { followUp };
}

/** Where a signed-out visitor to `url` goes: Login, which comes back to `url` once they have signed in. */
export function loginUrlTree(router: Router, url: string): UrlTree {
  return router.createUrlTree(['/login'], { queryParams: loginQueryFor(url) });
}

/**
 * A guard for a page that needs someone signed in. It decides only once the API has said who is signed in (the session
 * is a cookie the app cannot read). A visitor goes to Login and back to the page afterwards; someone signed in without
 * what `allowed` asks for is refused, as before.
 */
export function signedInGuard(allowed: (account: AccountService) => boolean): CanActivateFn {
  return (_route, state) => {
    const account = inject(AccountService);
    const router = inject(Router);
    return account.whenKnown().pipe(map(() => account.isLoggedIn() ? allowed(account) : loginUrlTree(router, state.url)));
  };
}

/** The query every link to Login carries: the page the visitor is on, kept up to date as they move about. */
@Injectable({ providedIn: 'root' })
export class SignInLink {
  private readonly router = inject(Router);
  private readonly url = toSignal(
    this.router.events.pipe(filter(e => e instanceof NavigationEnd), map(e => e.urlAfterRedirects)),
    { initialValue: this.router.url },
  );

  /** For `[queryParams]` on a `routerLink="/login"`. */
  readonly queryParams = () => loginQueryFor(this.url());
}
