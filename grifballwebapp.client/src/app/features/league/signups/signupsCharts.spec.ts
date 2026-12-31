import type { SignupResponseDto, SignupsTimeslotDto } from '@api/models';
import { DEFAULT_HUD_COLORS } from '@shared/charts/hudColors';
import { availability, availabilityOption, cumulativeByDay, describeAvailability, signupsOverTimeOption, timeLabel } from './signupsCharts';

const colors = DEFAULT_HUD_COLORS;
const slot = (dayOfWeek: SignupsTimeslotDto['dayOfWeek'], time: string, isChecked = true): SignupsTimeslotDto => ({ dayOfWeek, time, isChecked, optionID: 1, noLongerOffered: null });
const signup = (timeslots: SignupsTimeslotDto[], timestamp = '2026-01-07T19:00:00Z'): SignupResponseDto => ({
  seasonID: 1, userID: 1, personName: 'Grif', timestamp, teamName: null, willCaptain: false, requiresAssistanceDrafting: false, region: null, timeslots,
});

describe('signupsCharts', () => {
  describe('availability', () => {
    it('counts the signups who checked each day and time, times in order, Monday first', () => {
      const data = availability([
        signup([slot('Monday', '21:00:00'), slot('Monday', '20:00:00', false), slot('Sunday', '20:00:00')]),
        signup([slot('Monday', '21:00:00')]),
      ]);
      expect(data.times).toEqual(['20:00:00', '21:00:00']);
      expect(data.counts[0]).toEqual([0, 2]);
      expect(data.counts[6]).toEqual([1, 0]);
    });

    it('says when most can play, or only how many signed up when nobody checked a time', () => {
      const data = availability([signup([slot('Friday', '20:30:00')]), signup([slot('Friday', '20:30:00')])]);
      expect(describeAvailability(data, 2)).toBe('When the 2 signups can play, by day and time. Most can play Friday at 8:30 PM: 2.');
      expect(describeAvailability(availability([signup([slot('Friday', '20:30:00', false)])]), 1)).toBe('When the 1 signups can play, by day and time.');
    });
  });

  it('says a time as people say it', () => {
    expect(timeLabel('20:00:00')).toBe('8 PM');
    expect(timeLabel('00:30:00')).toBe('12:30 AM');
    expect(timeLabel('12:05:00')).toBe('12:05 PM');
  });

  describe('availabilityOption', () => {
    it('draws a cell a day and time, colored up to the busiest, with the count in its tooltip', () => {
      const data = availability([signup([slot('Tuesday', '20:00:00')])]);
      const option = availabilityOption(data, 3)(colors);
      const cells = (option.series as { data: number[][] }[])[0].data;
      expect(cells).toContain([0, 1, 1]);
      expect(cells).toHaveSize(7);
      expect((option.visualMap as { max: number }).max).toBe(1);
      expect((option.tooltip as { formatter: (p: unknown) => string }).formatter({ value: [0, 1, 1] })).toBe('Tuesday 8 PM: <b>1</b> of 3 can play');
    });
  });

  describe('cumulativeByDay', () => {
    it('counts a day in league time, so an evening\'s signups are that day\'s', () => {
      // 8 PM and 11 PM Eastern on Jan 5 (01:00 and 04:00 UTC on the 6th), then noon Eastern on the 6th
      expect(cumulativeByDay(['2026-01-06T01:00:00Z', '2026-01-06T04:00:00Z', '2026-01-06T17:00:00Z'])).toEqual([2, 3]);
    });

    it('adds the signups up day by day from the first, a day with none keeping the total', () => {
      expect(cumulativeByDay(['2026-01-03T10:00:00Z', '2026-01-01T10:00:00Z', '2026-01-01T23:00:00Z'])).toEqual([2, 2, 3]);
      expect(cumulativeByDay([])).toEqual([]);
    });
  });

  describe('signupsOverTimeOption', () => {
    it('draws this season, and the season before as a dashed line when there is one', () => {
      const alone = signupsOverTimeOption([1, 3], null, null)(colors);
      expect(alone.series as unknown[]).toHaveSize(1);
      const both = signupsOverTimeOption([1, 3], [2, 2, 5], 'Fall 2025')(colors);
      const series = both.series as { name: string; lineStyle: { type?: string } }[];
      expect(series.map(s => s.name)).toEqual(['This season', 'Fall 2025']);
      expect(series[1].lineStyle.type).toBe('dashed');
      expect((both.xAxis as { data: string[] }).data).toEqual(['Day 1', 'Day 2', 'Day 3']);
    });
  });
});
