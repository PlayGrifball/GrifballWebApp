import { appRelativePath } from '@core/auth/account.service';

/** The API's external sign-in for `provider` (Discord when none), coming back to the follow-up if it is a path on this site. */
export function externalSignInUrl(followUp: string | null | undefined, provider?: string): string {
  const path = appRelativePath(followUp);
  const query: string[] = [];
  if (path !== null)
    query.push('followUp=' + encodeURIComponent(path));
  if (provider)
    query.push('provider=' + provider);
  return '/api/identity/external-login' + (query.length ? '?' + query.join('&') : '');
}
