import { isSignedInGuard } from './isSignedIn.guard';
import { setUpGuard } from './guard.testing';

describe('isSignedInGuard', () => {
  it('allows anyone signed in', async () => {
    const g = setUpGuard(isSignedInGuard, {});
    g.state.loggedIn = true;
    expect(await g.decide()).toBe(true);
  });

  it('sends a visitor to Login, to come back to the page', async () => {
    const g = setUpGuard(isSignedInGuard, {});
    expect(g.serialize(await g.decide('/season/13/signupForm'))).toBe('/login?followUp=%2Fseason%2F13%2FsignupForm');
  });

  it('does not decide before the API has said who is signed in', () => {
    const g = setUpGuard(isSignedInGuard, {});
    let decided = false;
    g.run().subscribe(() => decided = true);
    expect(decided).toBe(false);
  });
});
