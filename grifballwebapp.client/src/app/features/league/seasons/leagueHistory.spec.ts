import { DEFAULT_HUD_COLORS } from '@shared/charts/hudColors';
import { describeHistory, leagueHistoryOption, playersByYear } from './leagueHistory';

describe('leagueHistory', () => {
  it('adds up each game\'s players a year, filling the years between with none', () => {
    const data = playersByYear([
      { start: '2008-03-01T00:00:00Z', gameVersionName: 'Halo 3', players: 40 },
      { start: '2008-09-01T00:00:00Z', gameVersionName: 'Halo 3', players: 30 },
      { start: '2010-01-01T00:00:00Z', gameVersionName: null, players: 12 },
    ]);
    expect(data.years).toEqual(['2008', '2009', '2010']);
    expect(data.games).toEqual(['Halo 3', 'Other']);
    expect(data.players.get('Halo 3')).toEqual([70, 0, 0]);
    expect(data.players.get('Other')).toEqual([0, 0, 12]);
  });

  it('has nothing for no seasons', () => {
    expect(playersByYear([])).toEqual({ years: [], games: [], players: new Map() });
  });

  it('stacks a bar a game for each year', () => {
    const option = leagueHistoryOption(playersByYear([{ start: '2020-01-01T00:00:00Z', gameVersionName: 'MCC', players: 5 }]))(DEFAULT_HUD_COLORS);
    expect((option.series as { name: string; type: string; stack: string; data: number[] }[]).map(s => [s.name, s.type, s.stack, s.data])).toEqual([['MCC', 'bar', 'players', [5]]]);
  });

  it('says each year\'s players in words', () => {
    const data = playersByYear([{ start: '2020-01-01T00:00:00Z', gameVersionName: 'MCC', players: 5 }, { start: '2021-01-01T00:00:00Z', gameVersionName: 'Infinite', players: 7 }]);
    expect(describeHistory(data)).toBe('Players a year across Infinite, MCC: 2020 5, 2021 7');
  });
});
