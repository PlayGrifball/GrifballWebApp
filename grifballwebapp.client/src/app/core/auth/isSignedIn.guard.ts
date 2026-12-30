import { signedInGuard } from './signIn';

/** Any signed-in user: for a page that is of no use to a visitor (it is theirs to fill in). A visitor is sent to Login and back. */
export const isSignedInGuard = signedInGuard(() => true);
