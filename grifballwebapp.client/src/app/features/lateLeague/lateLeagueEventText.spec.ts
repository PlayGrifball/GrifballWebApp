import { formatValue, METRIC_OPTIONS, metricLabel, minGamesText, ranksBy } from './lateLeagueEventText';

describe('lateLeagueEventText', () => {
  it('lists every metric once, with a short name', () => {
    expect(METRIC_OPTIONS.map(o => o.value)).toEqual(['Wins', 'WinPercent', 'Goals', 'Kills', 'CarrierKills', 'KdRatio', 'MmrGained', 'Medal']);
    expect(metricLabel('CarrierKills')).toBe('Stops');
    expect(metricLabel('WinPercent')).toBe('Win %');
    expect(metricLabel('Nothing' as never)).toBe('Nothing');
  });

  it("names the medal of a medal event's ranking", () => {
    expect(ranksBy({ metric: 'Medal', medalName: 'Killing Spree' })).toBe('Medal: Killing Spree');
    expect(ranksBy({ metric: 'Medal', medalName: null })).toBe('Medal: unknown medal');
    expect(ranksBy({ metric: 'Kills', medalName: null })).toBe('Kills');
  });

  it('says the minimum in words', () => {
    expect(minGamesText(0)).toBe('no minimum games');
    expect(minGamesText(1)).toBe('a minimum of 1 game');
    expect(minGamesText(5)).toBe('a minimum of 5 games');
  });

  it("writes a value as its metric shows it", () => {
    expect(formatValue('WinPercent', 66.66)).toBe('66.7%');
    expect(formatValue('WinPercent', 50)).toBe('50%');
    expect(formatValue('KdRatio', 1.5)).toBe('1.50');
    expect(formatValue('MmrGained', 32)).toBe('+32');
    expect(formatValue('MmrGained', -12)).toBe('-12');
    expect(formatValue('MmrGained', 0)).toBe('0');
    expect(formatValue('Wins', 7)).toBe('7');
  });
});
