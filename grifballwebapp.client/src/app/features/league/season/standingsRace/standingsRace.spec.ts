import { DEFAULT_HUD_COLORS } from '@shared/charts/hudColors';
import { describeRace, standingsRaceOption } from './standingsRace';

describe('standingsRace', () => {
  const teams = [
    { teamID: 1, teamName: 'Reds & Co', places: [2, 1], wins: [0, 2] },
    { teamID: 2, teamName: 'Blues', places: [1, 2], wins: [1, 1] },
  ];
  const option = standingsRaceOption([1, 3], teams)(DEFAULT_HUD_COLORS);

  it('draws a line a team through its places, first at the top, its name at the end', () => {
    const series = option.series as { name: string; data: number[]; endLabel: { show: boolean } }[];
    expect(series.map(s => [s.name, s.data])).toEqual([['Reds & Co', [2, 1]], ['Blues', [1, 2]]]);
    expect(series[0].endLabel.show).toBeTrue();
    const yAxis = option.yAxis as { inverse: boolean; max: number; axisLabel: { formatter: (v: number) => string } };
    expect([yAxis.inverse, yAxis.max, yAxis.axisLabel.formatter(2)]).toEqual([true, 2, '#2']);
    expect((option.xAxis as { data: string[] }).data).toEqual(['Week 1', 'Week 3']);
  });

  it('says a team\'s place and wins that week in the tooltip, its name escaped', () => {
    const tooltip = (option.tooltip as { formatter: (p: unknown) => string }).formatter;
    expect(tooltip({ seriesIndex: 0, dataIndex: 1 })).toBe('<b>Reds &amp; Co</b><br>Week 3: #1, 2 wins');
  });

  it('says the race in words', () => {
    expect(describeRace([1, 3], teams)).toBe('Regular-season standings after each of 2 weeks: Reds & Co #2, #1; Blues #1, #2');
  });
});
