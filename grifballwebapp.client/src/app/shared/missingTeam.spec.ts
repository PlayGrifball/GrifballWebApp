import { missingTeam } from './missingTeam';

describe('missingTeam', () => {
  it('is unknown in an imported season, and still to come in one of the app\'s own', () => {
    expect(missingTeam(true)).toBe('Unknown team');
    expect(missingTeam(false)).toBe('TBD');
  });
});
