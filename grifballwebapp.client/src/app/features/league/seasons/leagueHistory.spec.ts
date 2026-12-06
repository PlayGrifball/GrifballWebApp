import { DEFAULT_HUD_COLORS } from '@shared/charts/hudColors';
import { leagueHistoryOption, playersByYear } from './leagueHistory';

describe('leagueHistory', () => {
  it('adds up each game\'s players a year, filling the years between with none', () => {
    const data = playersByYear([
      { start: '2008-03-01T00:00:00Z', gameVersionName: 'Halo 3', players: 40, teams: 8 },
      { start: '2008-09-01T00:00:00Z', gameVersionName: 'Halo 3', players: 30, teams: 6 },
      { start: '2010-01-01T00:00:00Z', gameVersionName: null, players: 12, teams: 3 },
    ]);
    expect(data.years).toEqual(['2008', '2009', '2010']);
    expect(data.games).toEqual(['Halo 3', 'Other']);
    expect(data.players.get('Halo 3')).toEqual([70, 0, 0]);
    expect(data.players.get('Other')).toEqual([0, 0, 12]);
  });

  it('has nothing for no seasons', () => {
    expect(playersByYear([])).toEqual({ years: [], games: [], players: new Map() });
  });

  it('stacks an area a game', () => {
    const option = leagueHistoryOption(playersByYear([{ start: '2020-01-01T00:00:00Z', gameVersionName: 'MCC', players: 5, teams: 1 }]))(DEFAULT_HUD_COLORS);
    expect((option.series as { name: string; stack: string; data: number[] }[]).map(s => [s.name, s.stack, s.data])).toEqual([['MCC', 'players', [5]]]);
  });
});
