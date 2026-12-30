import { isBlogWriterGuard } from './isBlogWriter.guard';
import { setUpGuard } from './guard.testing';

describe('isBlogWriterGuard', () => {
  let writer = false;
  const set = () => setUpGuard(isBlogWriterGuard, { isBlogWriter: () => writer });

  beforeEach(() => { writer = false; });

  it('allows a writer', async () => {
    const g = set();
    g.state.loggedIn = true;
    writer = true;
    expect(await g.decide()).toBe(true);
  });

  it('turns away someone signed in who is not one', async () => {
    const g = set();
    g.state.loggedIn = true;
    expect(await g.decide()).toBe(false);
  });

  it('sends a visitor to Login, to come back to the page', async () => {
    const g = set();
    expect(g.serialize(await g.decide('/blog/new'))).toBe('/login?followUp=%2Fblog%2Fnew');
  });

  it('waits until the user is known', () => {
    const g = set();
    let decided = false;
    g.run().subscribe(() => decided = true);
    expect(decided).toBe(false);
    g.known.next(null);
    expect(decided).toBe(true);
  });
});
