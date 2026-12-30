import { TestBed } from '@angular/core/testing';
import { Router, UrlTree, provideRouter, type CanActivateFn, type ActivatedRouteSnapshot, type RouterStateSnapshot } from '@angular/router';
import { Observable, Subject, firstValueFrom } from 'rxjs';
import { AccountService } from './account.service';
import type { MetaInfoResponse } from './accessTokenResponse';

/** What the guards' specs share: an AccountService that answers when told, and a router to build Login's address with. */
export function setUpGuard(guard: CanActivateFn, account: Record<string, unknown>) {
  const known = new Subject<MetaInfoResponse | null>();
  const state = { loggedIn: false };
  TestBed.configureTestingModule({
    providers: [
      provideRouter([]),
      { provide: AccountService, useValue: { whenKnown: () => known, isLoggedIn: () => state.loggedIn, ...account } },
    ],
  });
  const run = (url = '/seasonManager?tab=x') => TestBed.runInInjectionContext(() =>
    guard({} as ActivatedRouteSnapshot, { url } as RouterStateSnapshot)) as Observable<boolean | UrlTree>;
  const decide = (url?: string): Promise<boolean | UrlTree> => {
    const result = firstValueFrom(run(url));
    known.next(null);
    return result;
  };
  const serialize = (tree: boolean | UrlTree) => TestBed.inject(Router).serializeUrl(tree as UrlTree);
  return { known, state, run, decide, serialize };
}
