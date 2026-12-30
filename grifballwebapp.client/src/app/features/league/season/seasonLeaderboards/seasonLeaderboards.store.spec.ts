import { signal } from '@angular/core';
import { TestBed } from '@angular/core/testing';
import { of, Subject, throwError } from 'rxjs';
import type { SeasonLiveDto, SeasonPlayerStatDto, SeasonSummaryDto } from '@api/models';
import { SeasonService } from '@api/services/season.service';
import { LiveService, type LiveMessage } from '@core/live/live.service';
import { LIVE_RELOAD_MS, LIVE_SPREAD_MS } from '@core/live/liveReload';
import { seasonInfo } from '@shared/testing/seasonInfo.stub';
import { SeasonSummaryService } from '../seasonSummary';
import { SeasonLeaderboardsStore } from './seasonLeaderboards.store';

function summaryDto(id: number, changes: Partial<SeasonSummaryDto> = {}): SeasonSummaryDto {
  return {
    ...seasonInfo(id, { hasEnded: true }),
    teamCount: 4,
    hasRules: false,
    signupCount: 0,
    matchCount: 6,
    bracketMatchCount: 3,
    scheduledBracketMatchCount: 0,
    playerStatCount: 12,
    champions: [],
    awards: [], awardVotingOpen: false, awardVotingClosesAt: null,
    ...changes,
  };
}

function stat(id: number, gamertag: string): SeasonPlayerStatDto {
  return {
    playerSeasonStatID: id, userID: id + 100, gamertag, teamID: 40, teamName: 'Relentless', stintIndex: 1, isPlayoffs: false,
    isCombined: false, source: 'Matches', gamesPlayed: 10, gamesWithStats: 10, stopGames: 10, wins: 6, losses: 4, goals: 5, kills: 50, deaths: 25, assists: 4,
    kdRatio: 2, kdSpread: 25, carrierKills: 6, sprees: 1, multiKills: 2, exterminations: 0, punches: null, roleNote: null, swordKills: null, tradeNote: null, winPercent: 60,
    grabs: null, battingAverage: null, scoringAverage: null, combinedAverage: null,
    allPhasesBattingAverage: null, allPhasesScoringAverage: null, allPhasesCombinedAverage: null,
    playerPhaseBattingAverage: null, playerPhaseScoringAverage: null, playerPhaseCombinedAverage: null,
    playerSeasonBattingAverage: null, playerSeasonScoringAverage: null, playerSeasonCombinedAverage: null,
  };
}

class FakeLive {
  topics: readonly string[] = [];
  listener: ((message: LiveMessage) => void) | null = null;
  watch(topics: readonly string[], listener: (message: LiveMessage) => void): () => void {
    this.topics = topics;
    this.listener = listener;
    return () => {
      this.listener = null;
    };
  }
}

describe('SeasonLeaderboardsStore', () => {
  let seasons: jasmine.SpyObj<SeasonService>;
  let summaries: jasmine.SpyObj<SeasonSummaryService>;
  let live: FakeLive;
  let store: SeasonLeaderboardsStore;

  beforeEach(() => {
    live = new FakeLive();
    seasons = jasmine.createSpyObj<SeasonService>('SeasonService', ['getCurrentSeasonId', 'getSeasonPlayerStats']);
    summaries = jasmine.createSpyObj<SeasonSummaryService>('SeasonSummaryService', ['get']);
    seasons.getCurrentSeasonId.and.returnValue(of(9));
    seasons.getSeasonPlayerStats.and.returnValue(of([stat(1, 'Alpha')]));
    summaries.get.and.callFake((id: number) => of(summaryDto(id)));

    TestBed.configureTestingModule({
      providers: [
        SeasonLeaderboardsStore,
        { provide: SeasonService, useValue: seasons },
        { provide: SeasonSummaryService, useValue: summaries },
        { provide: LiveService, useValue: live },
      ],
    });
    store = TestBed.inject(SeasonLeaderboardsStore);
  });

  it('does nothing while seasonID is undefined and skips live topics when shownSeasonID is 0', () => {
    TestBed.tick();
    expect(summaries.get).not.toHaveBeenCalled();
    expect(live.topics).toEqual([]);
  });

  it('loads the summary and player stats for the given seasonID', () => {
    store.seasonID.use(signal(5));
    TestBed.tick();

    expect(seasons.getCurrentSeasonId).not.toHaveBeenCalled();
    expect(summaries.get).toHaveBeenCalledWith(5);
    expect(seasons.getSeasonPlayerStats).toHaveBeenCalledWith({ seasonID: 5 });
    expect(store.shownSeasonID()).toBe(5);
    expect(store.summaryDone()).toBeTrue();
    expect(store.summaryFailed()).toBeFalse();
    expect(store.statsLoaded()).toBeTrue();
    expect(store.statsFailed()).toBeFalse();
    expect(store.stats().map(s => s.gamertag)).toEqual(['Alpha']);
    expect(store.noStats()).toBeFalse();
  });

  it('resolves seasonID 0 to the current season', () => {
    store.seasonID.use(signal(0));
    TestBed.tick();

    expect(seasons.getCurrentSeasonId).toHaveBeenCalled();
    expect(summaries.get).toHaveBeenCalledWith(9);
    expect(seasons.getSeasonPlayerStats).toHaveBeenCalledWith({ seasonID: 9 });
    expect(store.shownSeasonID()).toBe(9);
  });

  it('flags noStats when an ended or historical season has 0 player stats', () => {
    summaries.get.and.returnValue(of(summaryDto(5, { playerStatCount: 0 })));
    store.seasonID.use(signal(5));
    TestBed.tick();

    expect(store.noStats()).toBeTrue();
  });

  it('drops a stale summary when the season changes before it arrives', () => {
    const late = new Subject<SeasonSummaryDto>();
    summaries.get.and.callFake((id: number) => id === 5 ? late : of(summaryDto(8, { seasonName: 'Season 8' })));

    const seasonID = signal(5);
    store.seasonID.use(seasonID);
    TestBed.tick();
    seasonID.set(8);
    TestBed.tick();

    late.next(summaryDto(5, { seasonName: 'Season 5' }));
    expect(store.summary()?.seasonName).toBe('Season 8');
  });

  it('updates summary and stats in place on matching live payloads, ignores other seasons, and reloads on reconnect or missing summary', () => {
    jasmine.clock().install();
    try {
      summaries.get.and.returnValue(of(summaryDto(5, { playerStatCount: 0 })));
      store.seasonID.use(signal(5));
      TestBed.tick();
      expect(store.noStats()).toBeTrue();

      const other: SeasonLiveDto = { seasonID: 99, summary: null, standings: [], scheduled: [], unscheduled: [], calendar: { dates: null, matches: [] }, playerStats: [stat(9, 'Other')] };
      live.listener!({ topic: 'season:99', data: other });
      expect(store.stats().map(s => s.gamertag)).toEqual(['Alpha']);

      const payload: SeasonLiveDto = {
        seasonID: 5,
        summary: summaryDto(5, { playerStatCount: 1 }),
        standings: [],
        scheduled: [],
        unscheduled: [], calendar: { dates: null, matches: [] },
        playerStats: [stat(2, 'Bravo')],
      };
      live.listener!({ topic: 'season:5', data: payload });
      expect(store.stats().map(s => s.gamertag)).toEqual(['Bravo']);
      expect(store.noStats()).toBeFalse();

      summaries.get.calls.reset();
      seasons.getSeasonPlayerStats.calls.reset();
      // Missing summary schedules a full reload
      live.listener!({ topic: 'season:5', data: { ...payload, summary: null, playerStats: [stat(3, 'Charlie')] } });
      expect(store.stats().map(s => s.gamertag)).toEqual(['Charlie']);
      jasmine.clock().tick(LIVE_RELOAD_MS + LIVE_SPREAD_MS);
      expect(summaries.get).toHaveBeenCalledWith(5);
      expect(seasons.getSeasonPlayerStats).toHaveBeenCalledWith({ seasonID: 5 });
    } finally {
      jasmine.clock().uninstall();
    }
  });

  it('marks done and failed flags when loading or resolving current season fails', () => {
    summaries.get.and.returnValue(throwError(() => new Error('down')));
    seasons.getSeasonPlayerStats.and.returnValue(throwError(() => new Error('down')));
    store.seasonID.use(signal(5));
    TestBed.tick();

    expect(store.summaryDone()).toBeTrue();
    expect(store.summaryFailed()).toBeTrue();
    expect(store.statsLoaded()).toBeTrue();
    expect(store.statsFailed()).toBeTrue();
    expect(store.summary()).toBeNull();

    seasons.getCurrentSeasonId.and.returnValue(throwError(() => new Error('down')));
    store.seasonID.use(signal(0));
    TestBed.tick();
    expect(store.summaryDone()).toBeTrue();
    expect(store.summaryFailed()).toBeTrue();
    expect(store.statsLoaded()).toBeTrue();
    expect(store.statsFailed()).toBeTrue();
  });
});
