import { stat } from './seasonStat.stub';
import { DEFAULT_HUD_COLORS } from '@shared/charts/hudColors';
import { carryOption, carryPoints, LEADERS_SHOWN, statLeaders, statLeadersOption, teamStrengthOption, teamStrengths } from './seasonCharts';


const colors = DEFAULT_HUD_COLORS;

describe('seasonCharts', () => {
  describe('statLeaders', () => {
    it('gives the top players on the stat, best first, with the leaderboard\'s value text', () => {
      const leaders = statLeaders([stat(1, 'Low', { goals: 2 }), stat(2, 'High', { goals: 9 }), stat(3, 'Mid', { goals: 5 })], 'goals');
      expect(leaders.map(l => [l.gamertag, l.value])).toEqual([['High', 9], ['Mid', 5], ['Low', 2]]);
      expect(leaders[0]).toEqual(jasmine.objectContaining({ userID: 102, valueText: '9' }));
    });

    it('leaves out a player without the games a rate needs, and keeps to the top ten', () => {
      const rows = Array.from({ length: 14 }, (_, i) => stat(i + 1, `P${i + 1}`, { goals: i + 1 }));
      rows.push(stat(99, 'Few games', { gamesPlayed: 2, goals: 40 }));
      const leaders = statLeaders(rows, 'goalsPerGame');
      expect(leaders).toHaveSize(LEADERS_SHOWN);
      expect(leaders.map(l => l.gamertag)).not.toContain('Few games');
      expect(leaders[0].gamertag).toBe('P14');
    });
  });

  describe('statLeadersOption', () => {
    it('draws the leader last (top of the axis) and in gold, labeling each bar with its value text', () => {
      const bars = [{ userID: 1, gamertag: 'A', value: 9, valueText: '9' }, { userID: 2, gamertag: 'B', value: 4, valueText: '4' }];
      const option = statLeadersOption(bars, 'Goals')(colors);
      expect((option.yAxis as { data: string[] }).data).toEqual(['B', 'A']);
      const series = (option.series as { data: { value: number; itemStyle: { color: string } }[]; label: { formatter: (p: { dataIndex: number }) => string } }[])[0];
      expect(series.data.map(d => d.itemStyle.color)).toEqual([colors.accent, colors.gold]);
      expect(series.label.formatter({ dataIndex: 1 })).toBe('9');
    });
  });

  describe('carryPoints', () => {
    it('plots goals against carrier stops a game, sized by games, with the player\'s team', () => {
      const axes = carryPoints([stat(1, 'Grif', { goals: 15, carrierKills: 5 })], () => 'Reds');
      expect(axes.x).toBe('Goals per game');
      expect(axes.points).toEqual([{ userID: 101, gamertag: 'Grif', teamName: 'Reds', x: 1.5, y: 0.5, games: 10 }]);
    });

    it('plots kills against deaths a game when the season has no goals or stops, and leaves out a player with no games', () => {
      const axes = carryPoints([stat(1, 'A', { goals: 0, carrierKills: 0 }), stat(2, 'B', { goals: 0, carrierKills: 0, gamesPlayed: 0 })], () => null);
      expect([axes.x, axes.y]).toEqual(['Kills per game', 'Deaths per game']);
      expect(axes.points.map(p => [p.gamertag, p.x, p.y])).toEqual([['A', 5, 2.5]]);
    });
  });

  describe('per-game denominators', () => {
    it("divides goals by the games with stats and stops by the games that record them, leaving a player with none off", () => {
      const axes = carryPoints([
        stat(1, 'Voted', { gamesPlayed: 10, gamesWithStats: 8, stopGames: 4, goals: 8, carrierKills: 2 }),
        stat(2, 'NoStops', { gamesPlayed: 10, gamesWithStats: 10, stopGames: 0, goals: 5, carrierKills: 0 }),
        stat(3, 'AllVotes', { gamesPlayed: 3, gamesWithStats: 0, stopGames: 0, goals: 0, carrierKills: 0 }),
      ], () => null);
      expect(axes.points).toEqual([{ userID: 101, gamertag: 'Voted', teamName: null, x: 1, y: 0.5, games: 8 }]);
    });

    it("gives a team's rates over its games with stats, and no stops for a team whose games record none", () => {
      const teams = teamStrengths([
        stat(1, 'A', { teamName: 'Reds', gamesPlayed: 10, gamesWithStats: 5, stopGames: 5, goals: 5, kills: 10, carrierKills: 10 }),
        stat(2, 'B', { teamName: 'Blues', gamesWithStats: 4, stopGames: 0, goals: 2, kills: 8, carrierKills: 0 }),
      ]);
      expect(teams).toEqual([
        { teamName: 'Blues', goals: 0.5, kills: 2, stops: 0 },
        { teamName: 'Reds', goals: 1, kills: 2, stops: 2 },
      ]);
    });
  });

  describe('carryOption', () => {
    it('gives each team a series of its own, and escapes names in the tooltip', () => {
      const axes = carryPoints([stat(1, '<A>'), stat(2, 'B'), stat(3, 'C')], id => (id === 103 ? null : 'Reds & Co'));
      const option = carryOption(axes)(colors);
      const series = option.series as { name: string; data: { point: unknown }[] }[];
      expect(series.map(s => [s.name, s.data.length])).toEqual([['Reds & Co', 2], ['No team', 1]]);
      const tooltip = (option.tooltip as { formatter: (p: unknown) => string }).formatter({ data: series[0].data[0] });
      expect(tooltip).toContain('&lt;A&gt;');
      expect(tooltip).toContain('Reds &amp; Co');
    });
  });

  describe('teamStrengths', () => {
    it('gives each team\'s goals, kills and stops per player-game, its lines added up, teams by name', () => {
      const teams = teamStrengths([
        stat(1, 'A', { teamName: 'Zeds', goals: 10, kills: 40, carrierKills: 0 }),
        stat(2, 'B', { teamName: 'Zeds', goals: 0, kills: 20, carrierKills: 10 }),
        stat(3, 'C', { teamName: 'Alphas', gamesPlayed: 5, goals: 5, kills: 5, carrierKills: 5 }),
      ]);
      expect(teams).toEqual([
        { teamName: 'Alphas', goals: 1, kills: 1, stops: 1 },
        { teamName: 'Zeds', goals: 0.5, kills: 3, stops: 0.5 },
      ]);
    });

    it('leaves out lines without a team and teams without games', () => {
      const teams = teamStrengths([stat(1, 'Sub', { teamID: null, teamName: null }), stat(2, 'Idle', { teamName: 'Idle', gamesPlayed: 0 })]);
      expect(teams).toEqual([]);
    });
  });

  describe('teamStrengthOption', () => {
    it('draws a group of three bars a team, slanting names when there are many teams', () => {
      const few = teamStrengths([stat(1, 'A', { teamName: 'One' })]);
      const option = teamStrengthOption(few)(colors);
      expect((option.series as { name: string }[]).map(s => s.name)).toEqual(['Goals', 'Kills', 'Carrier stops']);
      expect((option.xAxis as { axisLabel: { rotate: number; overflow: string } }).axisLabel).toEqual(jasmine.objectContaining({ rotate: 0, overflow: 'truncate' }));
      const many = teamStrengths(Array.from({ length: 8 }, (_, i) => stat(i, 'P', { teamName: `T${i}` })));
      expect((teamStrengthOption(many)(colors).xAxis as { axisLabel: { rotate: number } }).axisLabel.rotate).toBe(30);
    });
  });

  it('says no team in the carry tooltip for a player without one', () => {
    const axes = carryPoints([stat(1, 'Sub'), stat(2, 'Grif')], () => null);
    const option = carryOption(axes)(colors);
    const point = (option.series as { data: unknown[] }[])[0].data[0];
    expect((option.tooltip as { formatter: (p: unknown) => string }).formatter({ data: point })).toMatch(/^<b>Sub<\/b><br>/);
  });
});
