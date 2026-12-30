import { signedInGuard } from './signIn';

/** Whoever writes the blog: the Writer role, commissioners and sysadmins (the blog API's role check). Waits until the API has said
 * who is signed in (the session is a cookie the app cannot read); a visitor is sent to Login and back. */
export const isBlogWriterGuard = signedInGuard(account => account.isBlogWriter());
