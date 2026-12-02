import { ComponentFixture, TestBed } from '@angular/core/testing';
import { provideRouter } from '@angular/router';
import { of } from 'rxjs';
import type { SeasonPlayerStatDto, SeasonSummaryDto } from '@api/models';
import { SeasonService } from '@api/services/season.service';
import { seasonInfo } from '@shared/testing/seasonInfo.stub';
import { SeasonSummaryService } from '../seasonSummary';
import { SeasonLeaderboardsComponent } from './seasonLeaderboards.component';

function summaryDto(id: number, changes: Partial<SeasonSummaryDto> = {}): SeasonSummaryDto {
  return {
    ...seasonInfo(id, { hasEnded: true }),
    teamCount: 4,
    signupCount: 0,
    matchCount: 6,
    bracketMatchCount: 3,
    playerStatCount: 15,
    champions: [],
    awards: [],
    ...changes,
  };
}

function stat(id: number, gamertag: string, changes: Partial<SeasonPlayerStatDto> = {}): SeasonPlayerStatDto {
  return {
    playerSeasonStatID: id, userID: id + 100, gamertag, teamID: 40, teamName: 'Relentless', stintIndex: 1, isPlayoffs: false,
    isCombined: false, source: 'Matches', gamesPlayed: 10, wins: 7, losses: 3, goals: 5, kills: 50, deaths: 25, assists: 4,
    kdRatio: 2, kdSpread: 25, carrierKills: 6, sprees: 1, multiKills: 2, exterminations: 0, punches: null, roleNote: null, swordKills: null, tradeNote: null, winPercent: 70,
    grabs: null, battingAverage: null, scoringAverage: null, combinedAverage: null, ...changes,
  };
}

describe('SeasonLeaderboardsComponent', () => {
  let fixture: ComponentFixture<SeasonLeaderboardsComponent>;
  let summaries: jasmine.SpyObj<SeasonSummaryService>;
  let seasons: jasmine.SpyObj<SeasonService>;

  beforeEach(async () => {
    seasons = jasmine.createSpyObj<SeasonService>('SeasonService', ['getCurrentSeasonId', 'getSeasonPlayerStats']);
    summaries = jasmine.createSpyObj<SeasonSummaryService>('SeasonSummaryService', ['get']);
    seasons.getCurrentSeasonId.and.returnValue(of(9));
    seasons.getSeasonPlayerStats.and.returnValue(of([
      stat(1, 'Alpha', { goals: 12, kills: 70, gamesPlayed: 10 }),
      stat(2, 'Bravo', { teamID: null, teamName: null, goals: 12, kills: 90, gamesPlayed: 6 }),
      stat(3, 'SubShort', { goals: 4, kills: 40, deaths: 2, kdRatio: 20, gamesPlayed: 2, roleNote: 'Sub' }),
    ]));
    summaries.get.and.callFake((id: number) => of(summaryDto(id)));

    await TestBed.configureTestingModule({
      imports: [SeasonLeaderboardsComponent],
      providers: [
        provideRouter([]),
        { provide: SeasonService, useValue: seasons },
        { provide: SeasonSummaryService, useValue: summaries },
      ],
    }).compileComponents();

    fixture = TestBed.createComponent(SeasonLeaderboardsComponent);
    fixture.componentRef.setInput('seasonID', '5');
  });

  const el = () => fixture.nativeElement as HTMLElement;
  const cardTitles = () => Array.from(el().querySelectorAll('.lb-card__title')).map(h => h.textContent!.trim());

  it('renders the ~15 primary stat cards, omitting Deaths and Losses, with Full table links and Sub labels', () => {
    fixture.detectChanges();

    expect(el().querySelector('h1')!.textContent).toBe('Leaderboards');
    const activeTab = el().querySelector('app-season-tabs .hud-tab--active')!;
    expect(activeTab.textContent!.trim()).toBe('Leaderboards');

    const titles = cardTitles();
    expect(titles).toContain('Goals');
    expect(titles).toContain('K/D');
    expect(titles).toContain('Exterminations');
    expect(titles).not.toContain('Deaths');
    expect(titles).not.toContain('Losses');
    expect(titles).toHaveSize(15);

    const goalsCard = el().querySelector('section[aria-labelledby="lb-card-goals"]')!;
    expect(goalsCard.querySelector('.lb-card__more')!.getAttribute('href')).toBe('/season/5?rankBy=goals#season-players');
    const ranks = Array.from(goalsCard.querySelectorAll('.lb-row__rank')).map(r => r.textContent!.trim());
    expect(ranks).toEqual(['1', '1', '3']);
    expect(goalsCard.textContent).toContain('Sub');

    // Rate card puts < 5 GP at bottom unranked
    const kdCard = el().querySelector('section[aria-labelledby="lb-card-kdRatio"]')!;
    const kdRows = Array.from(kdCard.querySelectorAll('.lb-row')).map(r => [
      r.querySelector('.lb-row__rank')!.textContent!.trim(),
      r.querySelector('.lb-row__player')!.textContent!.trim(),
    ]);
    expect(kdRows[2]).toEqual(['-', 'SubShort']);
  });

  it('caps each card at Top 15 and includes conditional ball/grabs cards when recorded', () => {
    const many = Array.from({ length: 20 }, (_, i) => stat(i + 1, `Player${i + 1}`, { goals: 30 - i, punches: 10 + i }));
    seasons.getSeasonPlayerStats.and.returnValue(of(many));
    fixture.detectChanges();

    expect(cardTitles()).toContain('Punches');
    const goalsCard = el().querySelector('section[aria-labelledby="lb-card-goals"]')!;
    expect(goalsCard.querySelectorAll('.lb-row')).toHaveSize(15);
  });

  it('filters cards by gamertag/team while preserving season rank, and hides phases for Tournaments', () => {
    summaries.get.and.returnValue(of(summaryDto(5, { format: 'Tournament' })));
    fixture.detectChanges();

    expect(el().querySelector('[aria-label="Phase"]')).toBeNull();
    const input = el().querySelector<HTMLInputElement>('.lb-search')!;
    input.value = 'SubShort';
    input.dispatchEvent(new Event('input'));
    fixture.detectChanges();

    const goalsCard = el().querySelector('section[aria-labelledby="lb-card-goals"]')!;
    const ranks = Array.from(goalsCard.querySelectorAll('.lb-row__rank')).map(r => r.textContent!.trim());
    expect(ranks).toEqual(['3']);
  });

  it('shows a data notice instead of cards when an ended or historical season has no stats', () => {
    const url = 'https://docs.google.com/spreadsheets/d/x';
    summaries.get.and.returnValue(of(summaryDto(5, { isHistorical: true, historicalSourceUrl: url, playerStatCount: 0 })));
    fixture.detectChanges();

    expect(el().querySelector('.lb-grid')).toBeNull();
    expect(el().querySelector('app-data-notice')!.textContent).toContain("Player stats weren't recorded for this season.");
    expect(el().querySelector('app-data-notice a')!.getAttribute('href')).toBe(url);
  });
});
