import { signedInGuard } from './signIn';

/** Commissioners or sysadmins (the match page's own "isStaff", and the stat flags API's role check). Waits until the
 * API has said who is signed in (the session is a cookie the app cannot read); a visitor is sent to Login and back. */
export const isStaffGuard = signedInGuard(account => account.isEventOrganizer() || account.isSysAdmin());
