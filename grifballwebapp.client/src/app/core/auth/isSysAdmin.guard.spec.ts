import { isSysAdminGuard } from './isSysAdmin.guard';
import { setUpGuard } from './guard.testing';

describe('isSysAdminGuard', () => {
  let sysAdmin = false;
  const set = () => setUpGuard(isSysAdminGuard, { isSysAdmin: () => sysAdmin });

  beforeEach(() => { sysAdmin = false; });

  it('allows a sys admin', async () => {
    const g = set();
    g.state.loggedIn = true;
    sysAdmin = true;
    expect(await g.decide()).toBe(true);
  });

  it('refuses someone signed in who is not one', async () => {
    const g = set();
    g.state.loggedIn = true;
    expect(await g.decide()).toBe(false);
  });

  it('sends a visitor to Login, to come back to the page', async () => {
    const g = set();
    expect(g.serialize(await g.decide('/usermanagement/edituser/2'))).toBe('/login?followUp=%2Fusermanagement%2Fedituser%2F2');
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
