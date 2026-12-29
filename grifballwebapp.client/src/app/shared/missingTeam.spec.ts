import { missingTeam } from './missingTeam';

describe('missingTeam', () => {
  it('is unknown in an imported season, and still to come in one of the app\'s own', () => {
    expect(missingTeam(true)).toBe('Unknown team');
    expect(missingTeam(false)).toBe('TBD');
  });

  it('is a BYE for one, in either', () => {
    expect([missingTeam(true, true), missingTeam(false, true)]).toEqual(['BYE', 'BYE']);
  });
});
