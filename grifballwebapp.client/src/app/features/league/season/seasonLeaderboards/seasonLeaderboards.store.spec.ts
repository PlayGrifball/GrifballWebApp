import { signal } from '@angular/core';
import { TestBed } from '@angular/core/testing';
import { of, Subject, throwError } from 'rxjs';
import type { SeasonLiveDto, SeasonPlayerStatDto, SeasonSummaryDto } from '@api/models';
import { SeasonService } from '@api/services/season.service';
import { LiveService, type LiveMessage } from '@core/live/live.service';
import { seasonInfo } from '@shared/testing/seasonInfo.stub';
import { SeasonSummaryService } from '../seasonSummary';
import { SeasonLeaderboardsStore } from './seasonLeaderboards.store';

function summaryDto(id: number, changes: Partial<SeasonSummaryDto> = {}): SeasonSummaryDto {
  return {
    ...seasonInfo(id, { hasEnded: true }),
    teamCount: 4,
    signupCount: 0,
    matchCount: 6,
    bracketMatchCount: 3,
    playerStatCount: 12,
    champions: [],
    awards: [],
    ...changes,
  };
}

function stat(id: number, gamertag: string): SeasonPlayerStatDto {
  return {
    playerSeasonStatID: id, userID: id + 100, gamertag, teamID: 40, teamName: 'Relentless', stintIndex: 1, isPlayoffs: false,
    isCombined: false, source: 'Matches', gamesPlayed: 10, wins: 6, losses: 4, goals: 5, kills: 50, deaths: 25, assists: 4,
    kdRatio: 2, kdSpread: 25, carrierKills: 6, sprees: 1, multiKills: 2, exterminations: 0, punches: null, roleNote: null, swordKills: null, tradeNote: null, winPercent: 60,
    grabs: null, battingAverage: null, scoringAverage: null, combinedAverage: null,
  };
}

class FakeLive {
  listener: ((message: LiveMessage) => void) | null = null;
  watch(_topics: readonly string[], listener: (message: LiveMessage) => void): () => void {
    this.listener = listener;
    return () => { this.listener = null; };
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

  it('loads the summary and player stats for the given seasonID', () => {
    store.seasonID.use(signal(5));
    TestBed.tick();

    expect(seasons.getCurrentSeasonId).not.toHaveBeenCalled();
    expect(summaries.get).toHaveBeenCalledWith(5);
    expect(seasons.getSeasonPlayerStats).toHaveBeenCalledWith({ seasonID: 5 });
    expect(store.shownSeasonID()).toBe(5);
    expect(store.summaryDone()).toBeTrue();
    expect(store.statsLoaded()).toBeTrue();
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

  it('updates stats in place when a live season payload arrives', () => {
    store.seasonID.use(signal(5));
    TestBed.tick();

    const payload: SeasonLiveDto = { seasonID: 5, summary: null, standings: [], scheduled: [], unscheduled: [], playerStats: [stat(2, 'Bravo')] };
    live.listener!({ topic: 'season:5', data: payload });
    expect(store.stats().map(s => s.gamertag)).toEqual(['Bravo']);
  });

  it('marks summaryDone and statsLoaded even when loading fails', () => {
    summaries.get.and.returnValue(throwError(() => new Error('down')));
    seasons.getSeasonPlayerStats.and.returnValue(throwError(() => new Error('down')));
    store.seasonID.use(signal(5));
    TestBed.tick();

    expect(store.summaryDone()).toBeTrue();
    expect(store.statsLoaded()).toBeTrue();
    expect(store.summary()).toBeNull();
  });
});
