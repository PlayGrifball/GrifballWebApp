import { ComponentFixture, TestBed } from '@angular/core/testing';
import { provideHttpClient, withXhr } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting, TestRequest } from '@angular/common/http/testing';
import { provideRouter } from '@angular/router';
import { SeasonPlayerStatsComponent } from './seasonPlayerStats.component';
import type { SeasonPlayerStatDto } from '@api/models';

function stat(id: number, gamertag: string, changes: Partial<SeasonPlayerStatDto> = {}): SeasonPlayerStatDto {
  return {
    playerSeasonStatID: id, userID: id + 100, gamertag, teamID: 40, teamName: 'Relentless', stintIndex: 1, isPlayoffs: false,
    isCombined: false, source: 'Manual', gamesPlayed: 10, gamesWithStats: changes.gamesPlayed ?? 10, stopGames: changes.gamesPlayed ?? 10, wins: 7, losses: 3, goals: 5, kills: 50, deaths: 25, assists: 4,
    kdRatio: 2, kdSpread: 25, carrierKills: 6, sprees: 1, multiKills: 2, exterminations: 0, punches: null, roleNote: null, swordKills: null, tradeNote: null, winPercent: null,
    grabs: null, battingAverage: null, scoringAverage: null, combinedAverage: null,
    allPhasesBattingAverage: null, allPhasesScoringAverage: null, allPhasesCombinedAverage: null,
    playerPhaseBattingAverage: null, playerPhaseScoringAverage: null, playerPhaseCombinedAverage: null,
    playerSeasonBattingAverage: null, playerSeasonScoringAverage: null, playerSeasonCombinedAverage: null, ...changes,
  };
}

const url = (seasonID: number) => `/api/seasons/${seasonID}/player-stats`;

describe('SeasonPlayerStatsComponent', () => {
  let fixture: ComponentFixture<SeasonPlayerStatsComponent>;
  let http: HttpTestingController;

  beforeEach(() => {
    TestBed.configureTestingModule({ providers: [provideHttpClient(withXhr()), provideHttpClientTesting(), provideRouter([])] });
    http = TestBed.inject(HttpTestingController);
    fixture = TestBed.createComponent(SeasonPlayerStatsComponent);
  });

  afterEach(() => http.verify());

  const el = () => fixture.nativeElement as HTMLElement;
  const players = () => Array.from(el().querySelectorAll('tbody tr')).map(r => r.querySelector('td a')!.textContent!.trim());
  const headers = () => Array.from(el().querySelectorAll('thead th')).map(th => th.textContent!.trim());

  /** Asks for the stats of a season (and team), answers with these and shows them. */
  async function load(seasonID: number, rows: SeasonPlayerStatDto[], teamID?: number): Promise<TestRequest> {
    fixture.componentRef.setInput('seasonID', seasonID);
    if (teamID !== undefined)
      fixture.componentRef.setInput('teamID', teamID);
    fixture.detectChanges();
    const req = http.expectOne(r => r.url === url(seasonID));
    req.flush(rows);
    await fixture.whenStable();
    fixture.detectChanges();
    return req;
  }

  describe("a season's stats", () => {
    beforeEach(async () => {
      const req = await load(12, [
        stat(1, 'Alpha', { tradeNote: 'Traded wk 3', goals: 5, kills: 50, gamesPlayed: 10 }),
        stat(2, 'Bravo', { teamID: null, teamName: null, kdRatio: null, goals: 9, kills: 30, gamesPlayed: 12 }),
        stat(3, 'Alpha', { userID: 101, isPlayoffs: true, teamName: 'Relentless', goals: 1, kills: 70, gamesPlayed: 3 }),
      ]);
      expect(req.request.params.has('teamID')).toBeFalse();
    });

    it("adds each player's phases together under All, with no phase column, linking players and their teams", () => {
      expect(players()).toEqual(['Bravo', 'Alpha']);
      expect(headers()[1]).toBe('Team');
      expect(headers()).not.toContain('Phase');
      const alpha = el().querySelectorAll('tbody tr')[1];
      expect(Array.from(alpha.querySelectorAll('a')).map(a => a.getAttribute('href'))).toEqual(['/profile/101', '/season/12/team/40']);
      expect(alpha.textContent).toContain('Traded wk 3');
      expect(fixture.componentInstance.shown()[1]).toEqual(jasmine.objectContaining({ gamesPlayed: 13, goals: 6, kills: 120, deaths: 50, kdRatio: 2.4 }));
      const bravo = el().querySelectorAll('tbody tr')[0];
      expect(bravo.textContent).toContain('No team');
      expect(bravo.textContent).toContain('-');
    });

    it('filters by phase, with a phase column', () => {
      const buttons = Array.from(el().querySelectorAll<HTMLButtonElement>('.stats-controls button'));
      buttons[2].click();
      fixture.detectChanges();
      expect(players()).toEqual(['Alpha']);
      expect(headers()).toContain('Phase');
      expect(el().querySelector('tbody tr')!.textContent).toContain('Playoffs');
      expect(buttons[2].getAttribute('aria-pressed')).toBe('true');
      buttons[1].click();
      fixture.detectChanges();
      expect(players()).toEqual(['Alpha', 'Bravo']);
    });

    it('filters by gamertag or team, and says when nobody matches', () => {
      const input = el().querySelector<HTMLInputElement>('input')!;
      input.value = 'brav';
      input.dispatchEvent(new Event('input'));
      fixture.detectChanges();
      expect(players()).toEqual(['Bravo']);
      input.value = 'relent';
      input.dispatchEvent(new Event('input'));
      fixture.detectChanges();
      expect(players()).toEqual(['Alpha']);
      input.value = 'nobody';
      input.dispatchEvent(new Event('input'));
      fixture.detectChanges();
      expect(players()).toEqual([]);
      expect(el().textContent).toContain('No players match.');
    });

    it('sorts by goals, kills or games played from the headers, most first, and flips on a second click', () => {
      fixture.componentInstance.phase.set('regular');
      fixture.detectChanges();
      const header = (name: string) => Array.from(el().querySelectorAll('thead th')).find(th => th.querySelector('button')?.textContent!.trim().startsWith(name))!;
      const click = (name: string) => {
        header(name).querySelector('button')!.click();
        fixture.detectChanges();
      };
      expect(header('Goals').getAttribute('aria-sort')).toBe('none');

      click('Goals');
      expect(players()).toEqual(['Bravo', 'Alpha']);
      expect(header('Goals').getAttribute('aria-sort')).toBe('descending');
      expect(header('Goals').querySelector('[aria-hidden="true"]')!.textContent).toBe('▼');

      click('Goals');
      expect(players()).toEqual(['Alpha', 'Bravo']);
      expect(header('Goals').getAttribute('aria-sort')).toBe('ascending');

      click('K');
      expect(fixture.componentInstance.shown().map(p => p.kills)).toEqual([50, 30]);
      expect(header('K').getAttribute('aria-sort')).toBe('descending');
      expect(header('Goals').getAttribute('aria-sort')).toBe('none');

      click('GP');
      expect(fixture.componentInstance.shown().map(p => p.gamesPlayed)).toEqual([12, 10]);

      click('GP');
      click('GP');
      expect(header('GP').getAttribute('aria-sort')).toBe('descending');
    });

    it('sorts the combined rows under All', () => {
      fixture.componentInstance.sortBy('kills');
      fixture.detectChanges();
      expect(fixture.componentInstance.shown().map(p => p.kills)).toEqual([120, 30]);
    });

    it('sorts only the rows the filters leave', () => {
      fixture.componentInstance.phase.set('playoffs');
      fixture.componentInstance.sortBy('kills');
      fixture.detectChanges();
      expect(fixture.componentInstance.shown().map(p => p.kills)).toEqual([70]);
    });

    it('starts over, without the last season\'s rows, when the season changes', async () => {
      fixture.componentRef.setInput('seasonID', 13);
      fixture.detectChanges();
      const req = http.expectOne(url(13));
      expect(players()).withContext('nothing stale while the next season loads').toEqual([]);
      expect(fixture.componentInstance.loaded()).toBeFalse();
      expect((fixture.nativeElement as HTMLElement).querySelector('app-skeleton')).withContext('rows held by a skeleton').not.toBeNull();
      req.flush([stat(4, 'Charlie')]);
      await fixture.whenStable();
      fixture.detectChanges();
      expect((fixture.nativeElement as HTMLElement).querySelector('app-skeleton')).toBeNull();
      expect(players()).toEqual(['Charlie']);
    });
  });

  describe("a team's stats", () => {
    it("asks for the team's rows only and leaves out the team column, keeping trade notes", async () => {
      const req = await load(5, [stat(1, 'Legendary'), stat(2, 'Runner', { isPlayoffs: true, tradeNote: 'From Blue' })], 41);
      expect(req.request.params.get('teamID')).toBe('41');
      expect(players()).toEqual(['Legendary', 'Runner']);
      expect(headers()).not.toContain('Team');
      const runner = el().querySelectorAll('tbody tr')[1];
      expect(runner.querySelectorAll('a')).toHaveSize(1);
      expect(runner.textContent).toContain('From Blue');
      expect(fixture.componentInstance.hasRows()).toBeTrue();
    });

    it('shows nothing at all when the team has no stats', async () => {
      await load(5, [], 42);
      expect(fixture.componentInstance.hasRows()).toBeFalse();
      expect(el().querySelector('table, input, button')).toBeNull();
      expect(el().textContent!.trim()).toBe('');
    });

    it('shows nothing while they load', () => {
      fixture.componentRef.setInput('seasonID', 5);
      fixture.componentRef.setInput('teamID', 41);
      fixture.detectChanges();
      expect(el().querySelector('table')).toBeNull();
      http.expectOne(r => r.url === url(5)).flush([]);
    });

    it('reloads when the team changes', async () => {
      await load(5, [stat(1, 'Legendary')], 41);
      fixture.componentRef.setInput('teamID', 42);
      fixture.detectChanges();
      http.expectOne(r => r.params.get('teamID') === '42').flush([stat(3, 'Bench Boss')]);
      await fixture.whenStable();
      fixture.detectChanges();
      expect(players()).toEqual(['Bench Boss']);
    });
  });

  describe('punches and sword kills', () => {
    it('shows them for a season whose games record them, a dash for a row without', async () => {
      await load(30, [stat(1, 'Puncher', { punches: 12, swordKills: 3 }), stat(2, 'Sheet Only')]);
      expect(headers().slice(-3)).toEqual(['Stops', 'Punches', 'Sword']);
      const cells = (row: number) => Array.from(el().querySelectorAll('tbody tr')[row].querySelectorAll('td')).slice(-2).map(td => td.textContent!.trim());
      expect(cells(0)).toEqual(['12', '3']);
      expect(cells(1)).toEqual(['-', '-']);
    });

    it('leaves the columns out when no game records them', async () => {
      await load(31, [stat(1, 'Classic', { punches: null, swordKills: null })]);
      expect(headers()).not.toContain('Punches');
      expect(headers()).not.toContain('Sword');
    });
  });

  describe('grabs and grifball.com averages', () => {
    it('shows them when recorded, a dash for a row without', async () => {
      await load(32, [
        stat(1, 'Grif', { grabs: 30, battingAverage: 60.0, scoringAverage: 73.3, combinedAverage: 61.5 }),
        stat(2, 'Sub'),
      ]);
      expect(headers().slice(-5)).toEqual(['Stops', 'Grabs', 'Bat Avg', 'Score Avg', 'Comb Avg']);
      const cells = (row: number) => Array.from(el().querySelectorAll('tbody tr')[row].querySelectorAll('td')).slice(-4).map(td => td.textContent!.trim());
      expect(cells(0)).toEqual(['30', '60', '73.3', '61.5']);
      expect(cells(1)).toEqual(['-', '-', '-', '-']);
    });

    it('leaves the columns out when not recorded', async () => {
      await load(33, [stat(1, 'Classic')]);
      expect(headers()).not.toContain('Grabs');
      expect(headers()).not.toContain('Bat Avg');
    });
  });

  describe('leaderboard mode', () => {
    async function loadLeaderboard(rows: SeasonPlayerStatDto[], hidePhases = false): Promise<void> {
      fixture.componentRef.setInput('leaderboard', true);
      fixture.componentRef.setInput('hidePhases', hidePhases);
      await load(40, rows);
    }

    it('shows the # rank column, Rank by and Columns dropdowns side by side, all stats, and sub labels', async () => {
      await loadLeaderboard([
        stat(1, 'Alpha', { goals: 10, kills: 80, assists: 12, sprees: 4, multiKills: 3, exterminations: 1, gamesPlayed: 10 }),
        stat(2, 'Bravo', { teamID: null, teamName: null, goals: 10, kills: 60, gamesPlayed: 6 }),
        stat(3, 'Charlie', { goals: 4, kills: 20, gamesPlayed: 3, roleNote: 'Sub' }),
      ]);

      expect(headers().slice(0, 4)).toEqual(['#', 'Player', 'Team', 'GP']);
      expect(headers()).toContain('Goals/G');
      expect(headers()).toContain('Win %');
      expect(headers()).toContain('Exterms');
      expect(el().querySelectorAll('.stats-dropdowns mat-select')).toHaveSize(2);

      const ranks = Array.from(el().querySelectorAll('tbody tr')).map(r => r.querySelector('td')!.textContent!.trim());
      expect(ranks).toEqual(['1', '1', '3']);
      expect(el().querySelectorAll('tbody tr')[1].textContent).toContain('Sub');
      expect(el().querySelectorAll('tbody tr')[2].textContent).toContain('Sub');
    });

    it('puts under-5-GP players at the bottom unranked when ranking by a rate stat and shows the rate note', async () => {
      await loadLeaderboard([
        stat(1, 'SubStar', { gamesPlayed: 2, goals: 8, kills: 50, deaths: 5, kdRatio: 10 }),
        stat(2, 'Starter', { gamesPlayed: 8, goals: 16, kills: 80, deaths: 40, kdRatio: 2 }),
      ]);

      fixture.componentInstance.setMetric('kdRatio');
      fixture.detectChanges();

      expect(players()).toEqual(['Starter', 'SubStar']);
      const ranks = Array.from(el().querySelectorAll('tbody tr')).map(r => r.querySelector('td')!.textContent!.trim());
      expect(ranks).toEqual(['1', '-Unranked']);
      expect(el().querySelector('.stats-rate-note')!.textContent).toContain('Minimum 5 games with stats');
    });

    it("ranks a traded player over every team, as the leaderboard cards do, in a phase and under All", async () => {
      await loadLeaderboard([
        stat(1, 'Traded', { userID: 201, teamID: 40, teamName: 'Red', goals: 5, kills: 20, deaths: 10, gamesPlayed: 3 }),
        stat(2, 'Traded', { userID: 201, teamID: 41, teamName: 'Blue', stintIndex: 2, goals: 5, kills: 20, deaths: 10, gamesPlayed: 4 }),
        stat(3, 'Steady', { userID: 202, teamID: 42, teamName: 'Green', goals: 8, kills: 20, deaths: 20, kdRatio: 1, gamesPlayed: 6 }),
      ]);
      fixture.componentInstance.setMetric('kdRatio');
      fixture.detectChanges();

      // 3 GP + 4 GP = 7 GP clears the 5 GP rate minimum: a row, ranked first, not two unranked ones
      expect(players()).toEqual(['Traded', 'Steady']);
      const ranks = () => Array.from(el().querySelectorAll('tbody tr')).map(r => r.querySelector('td')!.textContent!.trim());
      expect(ranks()).toEqual(['1', '2']);

      fixture.componentInstance.phase.set('regular');
      fixture.detectChanges();
      expect(players()).toEqual(['Traded', 'Steady']);
      expect(ranks()).toEqual(['1', '2']);
    });

    it("finds a traded player by any of their teams, and lists each team with its own note", async () => {
      await loadLeaderboard([
        stat(1, 'Traded', { userID: 201, teamID: 40, teamName: 'Red', goals: 5, gamesPlayed: 3 }),
        stat(2, 'Traded', { userID: 201, teamID: 41, teamName: 'Blue', stintIndex: 2, goals: 5, gamesPlayed: 4, roleNote: 'Sub' }),
        stat(3, 'Steady', { userID: 202, teamID: 42, teamName: 'Green', goals: 8, gamesPlayed: 6 }),
      ]);
      const teamCell = () => el().querySelector('tbody tr td:nth-child(3)')!.textContent!.replace(/\s+/g, ' ').trim();
      expect(teamCell()).toMatch(/^Red · Blue\s*Sub$/);

      const input = el().querySelector<HTMLInputElement>('input[type=search]')!;
      for (const [query, found] of [['red', ['Traded']], ['blue', ['Traded']], ['green', ['Steady']]] as const) {
        input.value = query;
        input.dispatchEvent(new Event('input'));
        fixture.detectChanges();
        expect(players()).toEqual([...found]);
      }
    });

    it('filters columns via the preset dropdown while keeping the ranked metric column visible', async () => {
      await loadLeaderboard([stat(1, 'Alpha', { sprees: 5, exterminations: 2 })]);

      fixture.componentInstance.selectedPreset.set('scoring');
      fixture.detectChanges();
      expect(headers()).toContain('Goals/G');
      expect(headers()).not.toContain('W-L');
      expect(headers()).not.toContain('K');
      expect(headers()).not.toContain('Exterms');

      fixture.componentInstance.selectedPreset.set('combat');
      fixture.detectChanges();
      expect(headers()).toContain('K');
      expect(headers()).not.toContain('Goals');
      expect(headers()).not.toContain('W-L');

      fixture.componentInstance.selectedPreset.set('rates');
      fixture.detectChanges();
      expect(headers()).toContain('Win %');
      expect(headers()).not.toContain('Goals');
      expect(headers()).not.toContain('K');

      fixture.componentInstance.setMetric('exterminations');
      fixture.detectChanges();
      expect(headers().some(h => h.startsWith('Exterms'))).toBeTrue();
    });

    it('supports interactive Rank by and Columns dropdowns and clicking metric headers to sort and flip direction', async () => {
      await loadLeaderboard([
        stat(1, 'Alpha', { goals: 10, kills: 30, wins: 5, losses: 5, gamesPlayed: 10 }),
        stat(2, 'Bravo', { goals: 4, kills: 90, wins: 2, losses: 8, gamesPlayed: 10 }),
      ]);

      const selects = el().querySelectorAll<HTMLElement>('mat-select .mat-mdc-select-trigger');
      // Open Rank by dropdown and pick Kills
      selects[0].click();
      fixture.detectChanges();
      const killOpt = Array.from(document.querySelectorAll<HTMLElement>('mat-option')).find(o => o.textContent!.trim() === 'Kills')!;
      killOpt.click();
      fixture.detectChanges();
      expect(players()).toEqual(['Bravo', 'Alpha']);

      // Click Kills header to flip ascending, then W-L header to rank by Wins
      const headerBtn = (prefix: string) => Array.from(el().querySelectorAll('thead th button')).find(b => b.textContent!.trim().startsWith(prefix)) as HTMLButtonElement;
      headerBtn('K').click();
      fixture.detectChanges();
      expect(players()).toEqual(['Alpha', 'Bravo']);
      expect(fixture.componentInstance.sortDirection()).toBe('asc');

      headerBtn('W-L').click();
      fixture.detectChanges();
      expect(fixture.componentInstance.activeMetric()).toBe('wins');
      expect(players()).toEqual(['Alpha', 'Bravo']);

      // Ranking by losses keeps W-L aria-label clear
      fixture.componentInstance.setMetric('losses');
      fixture.detectChanges();
      expect(headerBtn('W-L').getAttribute('aria-label')).toBe('W-L, ranked by Losses');
      headerBtn('W-L').click();
      fixture.detectChanges();
      expect(fixture.componentInstance.sortDirection()).toBe('asc');

      // Open Columns dropdown and choose Core
      selects[1].click();
      fixture.detectChanges();
      const coreOpt = Array.from(document.querySelectorAll<HTMLElement>('mat-option')).find(o => o.textContent!.trim() === 'Core')!;
      coreOpt.click();
      fixture.detectChanges();
      expect(headers()).not.toContain('Exterms');
    });

    it('hides the rate note when filtering hides all under-5-GP players and formats 0 GP rates as -', async () => {
      await loadLeaderboard([
        stat(1, 'SubStar', { gamesPlayed: 0, goals: 0, kills: 0, deaths: 0, kdRatio: null }),
        stat(2, 'Starter', { gamesPlayed: 8, goals: 16, kills: 80, deaths: 40, kdRatio: 2 }),
      ]);

      fixture.componentInstance.setMetric('goalsPerGame');
      fixture.detectChanges();
      expect(el().querySelector('.stats-rate-note')).not.toBeNull();
      expect(el().querySelectorAll('tbody tr')[1].textContent).toContain('-');

      const input = el().querySelector<HTMLInputElement>('.stats-search')!;
      input.value = 'Starter';
      input.dispatchEvent(new Event('input'));
      fixture.detectChanges();
      expect(el().querySelector('.stats-rate-note')).toBeNull();
    });

    it('hides phase tabs when hidePhases is true', async () => {
      await loadLeaderboard([stat(1, 'Alpha')], true);
      expect(el().querySelector('[aria-label="Phase"]')).toBeNull();
    });
  });

  describe('initialMetric, initialPhase, and reset on route changes', () => {
    it('starts ranked by initialMetric and initialPhase, falls back when unavailable, and resets sortDirection when metric changes', async () => {
      fixture.componentRef.setInput('leaderboard', true);
      fixture.componentRef.setInput('initialMetric', 'punches');
      fixture.componentRef.setInput('initialPhase', 'playoffs');
      await load(41, [
        stat(1, 'GoalLeader', { goals: 12, kills: 20, isPlayoffs: true }),
        stat(2, 'KillLeader', { goals: 3, kills: 90, isPlayoffs: true }),
        stat(3, 'RegOnly', { goals: 99, kills: 99, isPlayoffs: false }),
      ]);

      // punches is unavailable on this season -> falls back to goals
      expect(fixture.componentInstance.activeMetric()).toBe('goals');
      expect(players()).toEqual(['GoalLeader', 'KillLeader']);

      // Flip sort direction twice (desc -> asc -> desc), then change initialMetric -> direction resets to desc
      fixture.componentInstance.sortBy('goals');
      fixture.detectChanges();
      expect(fixture.componentInstance.sortDirection()).toBe('asc');
      fixture.componentInstance.sortByMetric('goals');
      fixture.detectChanges();
      expect(fixture.componentInstance.sortDirection()).toBe('desc');

      fixture.componentRef.setInput('initialMetric', 'kills');
      fixture.detectChanges();
      expect(fixture.componentInstance.activeMetric()).toBe('kills');
      expect(fixture.componentInstance.sortDirection()).toBe('desc');
      expect(players()).toEqual(['KillLeader', 'GoalLeader']);
    });

    it('keeps ball and grab metrics and columns in leaderboard mode, falls back on unknown preset, and resets state on team change', async () => {
      fixture.componentRef.setInput('leaderboard', true);
      fixture.componentRef.setInput('hidePhases', true);
      fixture.componentRef.setInput('initialPhase', 'playoffs');
      await load(42, [
        stat(1, 'Alpha', { isPlayoffs: false, punches: 15, swordKills: 4, grabs: 12, battingAverage: 55, scoringAverage: 70, combinedAverage: 62.5 }),
        stat(2, 'SubPlayer', { isPlayoffs: true, roleNote: 'Sub', punches: 2, swordKills: 1, grabs: 20, battingAverage: 60, scoringAverage: 80, combinedAverage: 70 }),
      ], 40);

      expect(fixture.componentInstance.availableMetrics().some(m => m.id === 'punches')).toBeTrue();
      expect(fixture.componentInstance.availableMetrics().some(m => m.id === 'grabs')).toBeTrue();
      expect(players()).toEqual(['Alpha', 'SubPlayer']);
      expect(el().querySelectorAll('tbody tr')[1].textContent).toContain('Sub');

      fixture.componentInstance.selectedPreset.set('unknown' as never);
      fixture.componentInstance.setMetric('punches');
      fixture.detectChanges();
      expect(headers().some(h => h.startsWith('Punches'))).toBeTrue();
      expect(headers()).toContain('Grabs');

      // Switch to a non-leaderboard basic mode and confirm sortByMetric/metricHeader are harmless and non-basic columns ignore clicks
      fixture.componentRef.setInput('leaderboard', false);
      fixture.detectChanges();
      fixture.componentInstance.sortByMetric('kills');
      expect(fixture.componentInstance.metricHeader('goals').ariaSort).toBe('none');
      fixture.componentInstance.onColumnSort(fixture.componentInstance.visibleTableColumns().find(c => c.basicSort == null)!);
      expect(fixture.componentInstance.sort()).toBeNull();
    });

    it('hides the Phase column when hidePhases is true even if initialPhase is set', async () => {
      fixture.componentRef.setInput('leaderboard', true);
      fixture.componentRef.setInput('hidePhases', true);
      fixture.componentRef.setInput('initialPhase', 'playoffs');
      await load(40, [stat(1, 'Alpha', { isPlayoffs: false, goals: 10 })]);

      expect(fixture.componentInstance.showPhase()).toBeFalse();
      expect(headers()).not.toContain('Phase');
    });
  });
});

describe('SeasonPlayerStatsComponent failing', () => {
  let http: HttpTestingController;
  beforeEach(() => {
    TestBed.configureTestingModule({ providers: [provideHttpClient(withXhr()), provideHttpClientTesting(), provideRouter([])] });
    http = TestBed.inject(HttpTestingController);
  });
  afterEach(() => http.verify());

  it('shows an empty table when the stats cannot be loaded', async () => {
    const fixture = TestBed.createComponent(SeasonPlayerStatsComponent);
    fixture.componentRef.setInput('seasonID', 3);
    fixture.detectChanges();
    http.expectOne(url(3)).flush('', { status: 500, statusText: 'down' });
    await fixture.whenStable();
    fixture.detectChanges();
    expect(fixture.componentInstance.loaded()).toBeTrue();
    expect((fixture.nativeElement as HTMLElement).textContent).toContain('No players match.');
  });

  it("shows nothing for a team whose stats cannot be loaded", async () => {
    const fixture = TestBed.createComponent(SeasonPlayerStatsComponent);
    fixture.componentRef.setInput('seasonID', 3);
    fixture.componentRef.setInput('teamID', 9);
    fixture.detectChanges();
    http.expectOne(r => r.url === url(3)).flush('', { status: 500, statusText: 'down' });
    await fixture.whenStable();
    fixture.detectChanges();
    expect((fixture.nativeElement as HTMLElement).querySelector('table')).toBeNull();
  });
});
