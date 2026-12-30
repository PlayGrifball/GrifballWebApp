import { isStaffGuard } from './isStaff.guard';
import { setUpGuard } from './guard.testing';

describe('isStaffGuard', () => {
  let commissioner = false;
  let sysAdmin = false;
  const set = () => setUpGuard(isStaffGuard, { isEventOrganizer: () => commissioner, isSysAdmin: () => sysAdmin });

  beforeEach(() => { commissioner = false; sysAdmin = false; });

  it('allows a commissioner', async () => {
    const g = set();
    g.state.loggedIn = true;
    commissioner = true;
    expect(await g.decide()).toBe(true);
  });

  it('allows a sysadmin', async () => {
    const g = set();
    g.state.loggedIn = true;
    sysAdmin = true;
    expect(await g.decide()).toBe(true);
  });

  it('refuses someone signed in without the role', async () => {
    const g = set();
    g.state.loggedIn = true;
    expect(await g.decide()).toBe(false);
  });

  it('sends a visitor to Login, to come back to the page with its query', async () => {
    const g = set();
    expect(g.serialize(await g.decide('/seasonManager?tab=x'))).toBe('/login?followUp=%2FseasonManager%3Ftab%3Dx');
  });

  it('does not decide before the API has said who is signed in', () => {
    const g = set();
    let decided = false;
    g.run().subscribe(() => decided = true);
    expect(decided).toBe(false);
    g.known.next(null);
    expect(decided).toBe(true);
  });
});
