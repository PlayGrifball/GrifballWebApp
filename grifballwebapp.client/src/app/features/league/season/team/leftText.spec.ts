import { leftText } from './leftText';

describe('leftText', () => {
  it('says each reason a player left a team, as everyone sees it', () => {
    expect(['Traded', 'QuitSeasonEarly', 'Banned', 'RemovedByStaff'].map(why => leftText(why as never)))
      .toEqual(['Traded', 'Quit the season early', 'Banned', 'Removed by staff']);
  });
});
