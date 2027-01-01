import { ComponentFixture, TestBed } from '@angular/core/testing';
import { provideRouter } from '@angular/router';
import { of, Subject, throwError } from 'rxjs';
import type { SeasonPlayerStatDto, SeasonSummaryDto } from '@api/models';
import { SeasonService } from '@api/services/season.service';
import { seasonInfo } from '@shared/testing/seasonInfo.stub';
import { SeasonSummaryService } from '../seasonSummary';
import { describeSeasonLeaderboards, SeasonLeaderboardsComponent } from './seasonLeaderboards.component';

function summaryDto(id: number, changes: Partial<SeasonSummaryDto> = {}): SeasonSummaryDto {
  return {
    ...seasonInfo(id, { hasEnded: true }),
    teamCount: 4,
    hasRules: false,
    signupCount: 0,
    matchCount: 6,
    bracketMatchCount: 3,
    scheduledBracketMatchCount: 0,
    playerStatCount: 15,
    champions: [],
    awards: [], awardVotingOpen: false, awardVotingClosesAt: null,
    ...changes,
  };
}

function stat(id: number, gamertag: string, changes: Partial<SeasonPlayerStatDto> = {}): SeasonPlayerStatDto {
  return {
    playerSeasonStatID: id, userID: id + 100, gamertag, teamID: 40, teamName: 'Relentless', stintIndex: 1, isPlayoffs: false,
    isCombined: false, source: 'Matches', gamesPlayed: 10, gamesWithStats: changes.gamesPlayed ?? 10, stopGames: changes.gamesPlayed ?? 10, wins: 7, losses: 3, goals: 5, kills: 50, deaths: 25, assists: 4,
    kdRatio: 2, kdSpread: 25, carrierKills: 6, sprees: 1, multiKills: 2, exterminations: 0, punches: null, roleNote: null, swordKills: null, tradeNote: null, winPercent: 70,
    grabs: null, battingAverage: null, scoringAverage: null, combinedAverage: null,
    allPhasesBattingAverage: null, allPhasesScoringAverage: null, allPhasesCombinedAverage: null,
    playerPhaseBattingAverage: null, playerPhaseScoringAverage: null, playerPhaseCombinedAverage: null,
    playerSeasonBattingAverage: null, playerSeasonScoringAverage: null, playerSeasonCombinedAverage: null, ...changes,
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
      stat(1, 'Alpha', { goals: 12, kills: 70, gamesPlayed: 10, exterminations: 1, tradeNote: 'From Red' }),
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

  it('shows a skeleton while loading summary or stats, then renders the ~15 primary stat cards', () => {
    const pendingStats = new Subject<SeasonPlayerStatDto[]>();
    seasons.getSeasonPlayerStats.and.returnValue(pendingStats);
    fixture.detectChanges();
    expect(el().querySelector('app-skeleton')).not.toBeNull();
    expect(el().querySelector('.lb-grid')).toBeNull();

    pendingStats.next([
      stat(1, 'Alpha', { goals: 12, kills: 70, gamesPlayed: 10, exterminations: 1, tradeNote: 'From Red' }),
      stat(2, 'Bravo', { teamID: null, teamName: null, goals: 12, kills: 90, gamesPlayed: 6 }),
      stat(3, 'SubShort', { goals: 4, kills: 40, deaths: 2, kdRatio: 20, gamesPlayed: 2, roleNote: 'Sub' }),
    ]);
    fixture.detectChanges();
    expect(el().querySelector('app-skeleton')).toBeNull();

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
    expect(goalsCard.textContent).toContain('From Red');

    // Rate card puts < 5 GP at bottom unranked with accessible Unranked text
    const kdCard = el().querySelector('section[aria-labelledby="lb-card-kdRatio"]')!;
    const kdRows = Array.from(kdCard.querySelectorAll('.lb-row')).map(r => [
      r.querySelector('.lb-row__rank')!.textContent!.trim(),
      r.querySelector('.lb-row__player')!.textContent!.trim(),
    ]);
    expect(kdRows[2]).toEqual(['-Unranked', 'SubShort']);
  });

  it('caps each card at Top 15 and includes conditional ball and grab cards when recorded', () => {
    const many = Array.from({ length: 20 }, (_, i) => stat(i + 1, `Player${i + 1}`, {
      goals: 30 - i, punches: 10 + i, grabs: 15 + i, battingAverage: 55, scoringAverage: 70, combinedAverage: 62,
    }));
    seasons.getSeasonPlayerStats.and.returnValue(of(many));
    fixture.detectChanges();

    expect(cardTitles()).toContain('Punches');
    expect(cardTitles()).toContain('Grabs');
    expect(cardTitles()).toContain('Batting avg');
    const goalsCard = el().querySelector('section[aria-labelledby="lb-card-goals"]')!;
    expect(goalsCard.querySelectorAll('.lb-row')).toHaveSize(15);
  });

  it("ranks a player of both phases on the averages cards under All, by the server's averages over both", () => {
    const together = { playerSeasonBattingAverage: 54, playerSeasonScoringAverage: 60, playerSeasonCombinedAverage: 57 };
    seasons.getSeasonPlayerStats.and.returnValue(of([
      stat(1, 'PlayoffTeam', { gamesPlayed: 8, grabs: 10, battingAverage: 67, scoringAverage: 50, combinedAverage: 59, ...together }),
      stat(1, 'PlayoffTeam', { isPlayoffs: true, gamesPlayed: 3, grabs: 5, battingAverage: 25, scoringAverage: 80, combinedAverage: 53, ...together }),
      stat(2, 'MissedPlayoffs', { gamesPlayed: 10, grabs: 10, battingAverage: 40, scoringAverage: 30, combinedAverage: 35,
        playerPhaseBattingAverage: 40, playerPhaseScoringAverage: 30, playerPhaseCombinedAverage: 35 }),
    ]));
    fixture.detectChanges();

    const battingCard = el().querySelector('section[aria-labelledby="lb-card-battingAverage"]')!;
    const rows = Array.from(battingCard.querySelectorAll('.lb-row')).map(r => [
      r.querySelector('.lb-row__rank')!.textContent!.trim(),
      r.querySelector('.lb-row__player')!.textContent!.trim(),
    ]);
    expect(rows).toEqual([['1', 'PlayoffTeam'], ['2', 'MissedPlayoffs']]);
    expect(battingCard.textContent).toContain('54');
  });

  it('filters by phase while preserving phase on Full table links, resets on season change, and shows empty states', () => {
    seasons.getSeasonPlayerStats.and.returnValue(of([
      stat(1, 'Alpha', { isPlayoffs: false, goals: 10 }),
      stat(2, 'PlayoffStar', { isPlayoffs: true, goals: 8 }),
    ]));
    fixture.detectChanges();

    const phaseButtons = Array.from(el().querySelectorAll<HTMLButtonElement>('[aria-label="Phase"] button'));
    phaseButtons[2].click();
    fixture.detectChanges();

    const goalsCard = el().querySelector('section[aria-labelledby="lb-card-goals"]')!;
    expect(goalsCard.textContent).toContain('PlayoffStar');
    expect(goalsCard.textContent).not.toContain('Alpha');
    expect(goalsCard.querySelector('.lb-card__more')!.getAttribute('href')).toBe('/season/5?rankBy=goals&phase=playoffs#season-players');

    // Non-matching search shows "No players match."
    const input = el().querySelector<HTMLInputElement>('.lb-search')!;
    input.value = 'nobody';
    input.dispatchEvent(new Event('input'));
    fixture.detectChanges();
    expect(goalsCard.textContent).toContain('No players match.');

    // Switching season resets phase & search
    fixture.componentRef.setInput('seasonID', '0');
    fixture.detectChanges();
    expect(fixture.componentInstance.shownSeasonID()).toBe(9);
    expect(fixture.componentInstance.phase()).toBe('all');
    expect(fixture.componentInstance.query()).toBe('');

    // Empty phase message when stats array is empty
    seasons.getSeasonPlayerStats.and.returnValue(of([]));
    fixture.componentRef.setInput('seasonID', '6');
    fixture.detectChanges();
    expect(el().textContent).toContain('No player stats recorded for this phase yet.');
  });

  it('hides phases for Tournaments and keeps season rank when filtering', () => {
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

  it('shows an error alert when loading stats fails, and keeps rendering when only summary fails', () => {
    seasons.getSeasonPlayerStats.and.returnValue(throwError(() => new Error('down')));
    fixture.detectChanges();

    const alert = el().querySelector('[role="alert"]')!;
    expect(alert.textContent).toContain("couldn't be loaded");

    seasons.getSeasonPlayerStats.and.returnValue(of([stat(1, 'Alpha', { goals: 12 })]));
    summaries.get.and.returnValue(throwError(() => new Error('summary down')));
    fixture.componentRef.setInput('seasonID', '6');
    fixture.detectChanges();
    expect(el().querySelector('[role="alert"]')).toBeNull();
    expect(cardTitles()).toContain('Goals');
  });

  it('waits on a pending summary even after stats arrive and shows an alert when season 0 fails to resolve', () => {
    const pendingSummary = new Subject<SeasonSummaryDto>();
    summaries.get.and.returnValue(pendingSummary);
    fixture.detectChanges();
    expect(el().querySelector('app-skeleton')).not.toBeNull();

    seasons.getCurrentSeasonId.and.returnValue(throwError(() => new Error('no current season')));
    fixture.componentRef.setInput('seasonID', '0');
    fixture.detectChanges();
    expect(el().querySelector('[role="alert"]')).not.toBeNull();
  });

  it('filters by Regular season phase, omits phase param on tournaments, and hides rate note when only count cards show', () => {
    seasons.getSeasonPlayerStats.and.returnValue(of([
      stat(1, 'RegPlayer', { isPlayoffs: false, goals: 14 }),
      stat(2, 'PlayoffPlayer', { isPlayoffs: true, goals: 20 }),
    ]));
    fixture.detectChanges();

    el().querySelectorAll<HTMLButtonElement>('[aria-label="Phase"] button')[1].click();
    fixture.detectChanges();
    expect(fixture.componentInstance.phase()).toBe('regular');
    const goalsCard = el().querySelector('section[aria-labelledby="lb-card-goals"]')!;
    expect(goalsCard.querySelector('.lb-row__player')!.textContent!.trim()).toBe('RegPlayer');
    expect(goalsCard.querySelector('.lb-card__more')!.getAttribute('href')).toBe('/season/5?rankBy=goals&phase=regular#season-players');
    expect(goalsCard.querySelector('.lb-card__more')!.textContent).toContain('for Goals');

    // Tournament summary clears effective phase from regular to all (no phase query param)
    summaries.get.and.returnValue(of(summaryDto(6, { format: 'Tournament' })));
    seasons.getSeasonPlayerStats.and.returnValue(of([
      stat(1, 'SpreeOnly', { gamesPlayed: 5, wins: 0, losses: 0, winPercent: null, goals: 0, kills: 0, deaths: 0, assists: 0, kdRatio: null, kdSpread: 0, carrierKills: 0, sprees: 4, multiKills: 0 }),
    ]));
    fixture.componentRef.setInput('seasonID', '6');
    fixture.detectChanges();
    expect(cardTitles()).toEqual(['Games played', 'Sprees']);
    expect(fixture.componentInstance.hasRateCard()).toBeFalse();
    expect(el().querySelector('.lb-rate-note')).toBeNull();
    expect(el().querySelectorAll('.lb-card__more')[1].getAttribute('href')).toBe('/season/6?rankBy=sprees#season-players');
  });

  it('describes the season leaderboards page metadata with and without division', () => {
    expect(describeSeasonLeaderboards(summaryDto(5, { seasonName: 'Summer League 2010', division: 'Pro', leagueName: 'AGLA' }))).toEqual({
      title: 'Summer League 2010 – Pro · Leaderboards',
      description: 'Top players and stat leaders for Summer League 2010 – Pro (AGLA).',
      path: '/season/5/leaderboards',
    });
    expect(describeSeasonLeaderboards(summaryDto(12, { seasonName: 'Autumn Brawl', division: null, leagueName: 'Grifball' }))).toEqual({
      title: 'Autumn Brawl · Leaderboards',
      description: 'Top players and stat leaders for Autumn Brawl (Grifball).',
      path: '/season/12/leaderboards',
    });
  });

  it('hides cards whose values are all 0s, and shows the empty notice when every metric is 0', () => {
    seasons.getSeasonPlayerStats.and.returnValue(of([
      stat(1, 'Alpha', { sprees: 0, multiKills: 0, exterminations: 0, punches: 0 }),
      stat(2, 'Bravo', { sprees: 0, multiKills: 0, exterminations: 0, punches: 0 }),
    ]));
    fixture.detectChanges();

    const titles = cardTitles();
    expect(titles).toContain('Goals');
    expect(titles).not.toContain('Sprees');
    expect(titles).not.toContain('MultiKills');
    expect(titles).not.toContain('Exterminations');
    expect(titles).not.toContain('Punches');

    seasons.getSeasonPlayerStats.and.returnValue(of([
      stat(1, 'ZeroOnly', {
        gamesPlayed: 0, wins: 0, losses: 0, winPercent: 0,
        goals: 0, kills: 0, deaths: 0, assists: 0, kdRatio: 0, kdSpread: 0,
        carrierKills: 0, sprees: 0, multiKills: 0, exterminations: 0,
      }),
    ]));
    fixture.componentRef.setInput('seasonID', '10');
    fixture.detectChanges();

    expect(cardTitles()).toEqual([]);
    expect(el().textContent).toContain('No player stats recorded for this phase yet.');
  });

  it('merges traded and subbed stints by userID on cards, checks 5 GP rate eligibility on combined GP, and filters across all teams', () => {
    seasons.getSeasonPlayerStats.and.returnValue(of([
      stat(1, 'Traded', { userID: 201, teamID: 40, teamName: 'Red', goals: 10, kills: 30, deaths: 15, gamesPlayed: 3 }),
      stat(2, 'Traded', { userID: 201, teamID: 41, teamName: 'Blue', stintIndex: 2, goals: 10, kills: 30, deaths: 15, gamesPlayed: 3, tradeNote: 'From Red' }),
      stat(3, 'Steady', { userID: 202, teamID: 42, teamName: 'Green', goals: 15, kills: 30, deaths: 20, kdRatio: 1.5, gamesPlayed: 6 }),
    ]));
    fixture.detectChanges();

    const goalsCard = el().querySelector('section[aria-labelledby="lb-card-goals"]')!;
    const goalRows = Array.from(goalsCard.querySelectorAll('.lb-row'));
    expect(goalRows).toHaveSize(2);
    expect(goalRows[0].querySelector('.lb-row__player')!.textContent!.trim()).toBe('Traded');
    expect(goalRows[0].querySelector('.lb-row__val')!.textContent!.trim()).toBe('20');
    expect(goalRows[0].textContent).toContain('Red');
    expect(goalRows[0].textContent).toContain('Blue');
    expect(goalRows[0].textContent).toContain('6 GP');

    // Combined 3 + 3 = 6 GP meets MIN_RATE_GAMES = 5 on rate cards (K/D 2.0 vs Steady 1.5)
    const kdCard = el().querySelector('section[aria-labelledby="lb-card-kdRatio"]')!;
    const kdRows = Array.from(kdCard.querySelectorAll('.lb-row'));
    expect(kdRows.map(r => [r.querySelector('.lb-row__rank')!.textContent!.trim(), r.querySelector('.lb-row__player')!.textContent!.trim()])).toEqual([
      ['1', 'Traded'],
      ['2', 'Steady'],
    ]);

    // Each team of a merged player has the notes of its own rows
    expect(goalRows[0].querySelector('.lb-row__meta')!.textContent!.replace(/\s+/g, ' ')).toContain('Red · Blue (From Red)');
    expect(el().querySelector('section[aria-labelledby="lb-card-goalsPerGame"] .lb-card__badge')!.textContent).toBe('Min 5 games with stats');
    expect(el().querySelector('section[aria-labelledby="lb-card-winPercent"] .lb-card__badge')!.textContent).toBe('Min 5 GP');

    // Searching by the first team name still finds the merged player
    const input = el().querySelector<HTMLInputElement>('.lb-search')!;
    input.value = 'Red';
    input.dispatchEvent(new Event('input'));
    fixture.detectChanges();
    expect(Array.from(goalsCard.querySelectorAll('.lb-row')).map(r => r.querySelector('.lb-row__player')!.textContent!.trim())).toEqual(['Traded']);
  });

  it("leaves out the players with no value of a card's stat, and keeps the ones under 5 GP unranked", () => {
    seasons.getSeasonPlayerStats.and.returnValue(of([
      stat(1, 'Puncher', { punches: 9, swordKills: 1, gamesPlayed: 8 }),
      stat(2, 'Short', { punches: 4, swordKills: 1, gamesPlayed: 2 }),
      stat(3, 'NoPunches', { gamesPlayed: 8 }),
    ]));
    fixture.detectChanges();

    const players = (metric: string) => Array.from(el().querySelectorAll(`section[aria-labelledby="lb-card-${metric}"] .lb-row`))
      .map(r => [r.querySelector('.lb-row__player')!.textContent!.trim(), r.classList.contains('lb-row--unranked')]);
    expect(players('punches')).toEqual([['Puncher', false], ['Short', false]]);
    // A rate stat: the player under 5 GP stays, unranked
    expect(players('goalsPerGame')).toEqual([['NoPunches', false], ['Puncher', false], ['Short', true]]);
  });
});
