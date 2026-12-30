import { signedInGuard } from './signIn';

/** Sysadmins only. Waits until the API has said who is signed in (the session is a cookie the app cannot read); a visitor
 * is sent to Login and back. */
export const isSysAdminGuard = signedInGuard(account => account.isSysAdmin());
