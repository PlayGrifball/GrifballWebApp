import { DEFAULT_HUD_COLORS } from '@shared/charts/hudColors';
import { BY_GAME_SHOWN, leadersByGame, leadersByGameOption, PlayerByGame } from './leadersByGame';

const game = (gameVersionName: string | null, goals: number | null, kills = 0) => ({ gameVersionName, goals, kills, gamesPlayed: 1, carrierKills: null });
const player = (userID: number, byGame: PlayerByGame['byGame']): PlayerByGame => ({ userID, gamertag: `P${userID}`, byGame });

describe('leadersByGame', () => {
  it('ranks the players by their total and splits it by game, games in name order', () => {
    const data = leadersByGame([
      player(1, [game('Reach', 5), game('Halo 3', 10)]),
      player(2, [game('Halo 3', 20), game(null, 1)]),
      player(3, [game('Halo 3', null, 99)]),
    ], 'goals');
    expect(data.bars.map(b => [b.gamertag, b.total])).toEqual([['P2', 21], ['P1', 15]]);
    expect(data.games).toEqual(['Halo 3', 'Reach', 'Unknown game']);
    expect(data.bars[1].games.get('Reach')).toBe(5);
  });

  it('keeps the top ten', () => {
    const data = leadersByGame(Array.from({ length: 14 }, (_, i) => player(i + 1, [game('Halo 3', i + 1)])), 'goals');
    expect(data.bars).toHaveSize(BY_GAME_SHOWN);
    expect(data.bars[0].gamertag).toBe('P14');
  });

  it('stacks a series a game, the leader on top', () => {
    const option = leadersByGameOption(leadersByGame([player(1, [game('Halo 3', 1), game('Reach', 2)])], 'goals'))(DEFAULT_HUD_COLORS);
    expect((option.series as { name: string; stack: string; data: number[] }[]).map(s => [s.name, s.stack, s.data]))
      .toEqual([['Halo 3', 'total', [1]], ['Reach', 'total', [2]]]);
    expect((option.yAxis as { inverse: boolean; data: string[] })).toEqual(jasmine.objectContaining({ inverse: true, data: ['P1'] }));
  });

  it('puts tied players in gamertag order, and gives a player nothing in a game they never played', () => {
    const data = leadersByGame([player(2, [game('Reach', 3)]), player(1, [game('Halo 3', 3)])], 'goals');
    expect(data.bars.map(b => b.gamertag)).toEqual(['P1', 'P2']);
    const series = leadersByGameOption(data)(DEFAULT_HUD_COLORS).series as { name: string; data: number[] }[];
    expect(series.map(s => [s.name, s.data])).toEqual([['Halo 3', [3, 0]], ['Reach', [0, 3]]]);
  });
});
