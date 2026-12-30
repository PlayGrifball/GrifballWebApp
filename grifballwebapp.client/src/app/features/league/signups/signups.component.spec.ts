import { HttpErrorResponse } from '@angular/common/http';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import { provideRouter } from '@angular/router';
import { of, Subject, throwError } from 'rxjs';
import { SignupsComponent } from './signups.component';
import { SeasonService } from '@api/services/season.service';
import { SeasonHistoryService } from '@api/services/season-history.service';
import { SignupsService } from '@api/services/signups.service';
import { MatDialog } from '@angular/material/dialog';
import { StaffSignupDialogComponent } from './staffSignup/staffSignupDialog.component';
import { StaffWithdrawDialogComponent } from './staffSignup/staffWithdrawDialog.component';
import type { SignupResponseDto, SeasonSignupTimesDto, StaffSignupResultDto } from '@api/models';
import { SeasonSummaryService } from '../season/seasonSummary';
import { AccountService } from '@core/auth/account.service';
import { signal } from '@angular/core';
import type { SeasonSummaryDto } from '@api/models';

describe('SignupsComponent', () => {
  const organizer = signal(false);
  let fixture: ComponentFixture<SignupsComponent>;
  let component: SignupsComponent;
  let seasons: jasmine.SpyObj<SeasonService>;
  let history: jasmine.SpyObj<SeasonHistoryService>;
  let api: jasmine.SpyObj<SignupsService>;
  let summary: Partial<SeasonSummaryDto>;

  const signup = (personName: string, overrides: Partial<SignupResponseDto> = {}): SignupResponseDto =>
    ({
      seasonID: 0, userID: 0, personName, timestamp: '2026-01-07T19:00:00Z', teamName: `${personName}'s team`, willCaptain: false,
      requiresAssistanceDrafting: false, region: null, timeslots: [], ...overrides,
    });

  beforeEach(async () => {
    organizer.set(false);
    summary = { isHistorical: false, hasEnded: false, signupCount: 0 };
    api = jasmine.createSpyObj<SignupsService>('SignupsService', ['getSignups', 'withdrawSignupByStaff', 'getWithdrawals', 'allowSignupByStaff']);
    api.getWithdrawals.and.returnValue(of([]));
    seasons = jasmine.createSpyObj<SeasonService>('SeasonService', ['getCurrentSeasonId']);
    history = jasmine.createSpyObj<SeasonHistoryService>('SeasonHistoryService', ['getPreviousSignups']);
    history.getPreviousSignups.and.returnValue(of(null as unknown as SeasonSignupTimesDto));
    api.getSignups.and.returnValue(of([]));
    seasons.getCurrentSeasonId.and.returnValue(of(9));

    await TestBed.configureTestingModule({
      imports: [SignupsComponent],
      providers: [
        provideRouter([]),
        { provide: SignupsService, useValue: api },
        { provide: SeasonService, useValue: seasons },
        { provide: SeasonHistoryService, useValue: history },
        { provide: SeasonSummaryService, useValue: { get: () => of(summary) } },
        { provide: AccountService, useValue: { isEventOrganizer: organizer } },
      ]
    }).compileComponents();

    fixture = TestBed.createComponent(SignupsComponent);
    component = fixture.componentInstance;
    fixture.componentRef.setInput('seasonID', '3');
  });

  const rows = () => Array.from((fixture.nativeElement as HTMLElement).querySelectorAll('tr.mat-mdc-row'))
    .map(r => Array.from(r.querySelectorAll('td')).map(td => td.textContent!.trim()));

  /** Drawn, with every answer in (the resources' values come a microtask after them). */
  async function render(): Promise<void> {
    fixture.detectChanges();
    await fixture.whenStable();
    fixture.detectChanges();
  }

  it('says a backfilled season has no signup data, with its spreadsheet, in place of the table', async () => {
    summary = { isHistorical: true, hasEnded: true, signupCount: 0, historicalSourceUrl: 'https://docs.google.com/spreadsheets/d/x' };
    await render();
    const el = fixture.nativeElement as HTMLElement;
    expect(el.querySelector('app-data-notice')!.textContent).toContain("Signups weren't recorded for this season.");
    expect(el.querySelector('app-data-notice a')!.getAttribute('href')).toBe('https://docs.google.com/spreadsheets/d/x');
    expect(el.querySelector('table')).toBeNull();
  });

  it("says an ended season of the app's own has no signups, without a spreadsheet", async () => {
    summary = { isHistorical: false, hasEnded: true, signupCount: 0, historicalSourceUrl: null };
    await render();
    const el = fixture.nativeElement as HTMLElement;
    expect(el.querySelector('app-data-notice')!.textContent).toContain("Signups weren't recorded for this season.");
    expect(el.querySelector('app-data-notice a')).toBeNull();
    expect(el.querySelector('table')).toBeNull();
  });

  it("shows the table, empty, for a season of the app's own without signups yet", async () => {
    await render();
    const el = fixture.nativeElement as HTMLElement;
    expect(el.querySelector('app-data-notice')).toBeNull();
    expect(el.querySelector('table')).not.toBeNull();
    expect(el.textContent).toContain('0 signed up');
  });

  it('shows a skeleton in place of the table until the signups arrive', async () => {
    const answer = new Subject<SignupResponseDto[]>();
    api.getSignups.and.returnValue(answer);
    fixture.detectChanges();
    const el = fixture.nativeElement as HTMLElement;
    expect(el.querySelector('app-skeleton')).not.toBeNull();
    expect(el.querySelector('table')).toBeNull();
    answer.next([signup('Grif')]);
    answer.complete();
    await render();
    expect(el.querySelector('app-skeleton')).toBeNull();
    expect(rows()).toHaveSize(1);
  });

  it('says the signups could not be loaded, rather than that none signed up, and logs it', async () => {
    const err = spyOn(console, 'error');
    api.getSignups.and.returnValue(throwError(() => 'boom'));
    await render();
    expect(err).toHaveBeenCalledWith('Failed to load the signups', 'boom');
    const el = fixture.nativeElement as HTMLElement;
    expect(el.querySelector('[role="alert"]')!.textContent).toContain("The signups couldn't be loaded.");
    expect(el.textContent).not.toContain('signed up');
  });

  it('loads the signups for the season in the route', async () => {
    await render();
    expect(api.getSignups).toHaveBeenCalledWith({ seasonID: 3 });
    expect(seasons.getCurrentSeasonId).not.toHaveBeenCalled();
  });

  it('falls back to the current season when the route has none', async () => {
    fixture.componentRef.setInput('seasonID', '0');
    await render();
    expect(component.shownSeasonID()).toBe(9);
    expect(api.getSignups).toHaveBeenCalledWith({ seasonID: 9 });
  });

  it("replaces the signups with the new season's when the route moves to another season", async () => {
    api.getSignups.and.callFake(p => of([signup(p.seasonID === 3 ? 'Grif' : 'Simmons')]));
    await render();
    expect(rows().map(r => r[0])).toEqual([jasmine.stringContaining('Grif')]);

    fixture.componentRef.setInput('seasonID', '4');
    await render();

    expect(api.getSignups).toHaveBeenCalledWith({ seasonID: 4 });
    expect(component.shownSeasonID()).toBe(4);
    expect(rows().map(r => r[0])).toEqual([jasmine.stringContaining('Simmons')]);
    expect((fixture.nativeElement as HTMLElement).querySelector('app-season-tabs a')!.getAttribute('href')).toBe('/season/4');
  });

  it("cancels the previous season's signups when the route moves on before they arrive", async () => {
    const late = new Subject<SignupResponseDto[]>();
    api.getSignups.and.callFake(p => p.seasonID === 3 ? late : of([signup('Simmons')]));
    fixture.detectChanges();

    fixture.componentRef.setInput('seasonID', '4');
    fixture.detectChanges();
    expect(late.observed).toBeFalse();
    await render();

    expect(component.signUps().map(s => s.personName)).toEqual(['Simmons']);
  });

  it("asks for no current season once the route names one", async () => {
    const current = new Subject<number>();
    seasons.getCurrentSeasonId.and.returnValue(current);
    fixture.componentRef.setInput('seasonID', '0');
    fixture.detectChanges();

    fixture.componentRef.setInput('seasonID', '4');
    fixture.detectChanges();
    current.next(9);
    current.complete();
    await render();

    expect(api.getSignups).not.toHaveBeenCalledWith({ seasonID: 9 });
    expect(component.shownSeasonID()).toBe(4);
  });

  it('renders a row per signup', async () => {
    api.getSignups.and.returnValue(of([
      signup('Grif', { willCaptain: true }),
      signup('Simmons', { requiresAssistanceDrafting: true }),
    ]));
    await render();

    const r = rows();
    expect(r).toHaveSize(2);
    expect(r[0][0]).toBe('Grif');
    expect(r[0][2]).toBe("Grif's team");
    expect(r[0].slice(3)).toEqual(['true', 'false']);
    expect(r[1].slice(3)).toEqual(['false', 'true']);
  });

  it('charts when the signups can play and how they came in, and draws no charts without signups', async () => {
    api.getSignups.and.returnValue(of([
      signup('Grif', { timestamp: '2026-01-05T19:00:00Z', timeslots: [{ dayOfWeek: 'Monday', time: '20:00:00', isChecked: true, optionID: 1, noLongerOffered: null }] }),
      signup('Simmons', { timestamp: '2026-01-07T19:00:00Z', timeslots: [{ dayOfWeek: 'Monday', time: '20:00:00', isChecked: true, optionID: 1, noLongerOffered: null }] }),
    ]));
    await render();
    const label = (id: string) => (fixture.nativeElement as HTMLElement).querySelector(`section[aria-labelledby="${id}"] app-chart`)?.getAttribute('aria-label');
    expect(label('signup-availability')).toBe('When the 2 signups can play, by day and time. Most can play Monday at 8 PM: 2.');
    expect(label('signup-over-time')).toBe('Signups over 3 days since the first, 2 in all');
  });

  it('sets the signups against the season before\'s when there is one', async () => {
    api.getSignups.and.returnValue(of([signup('Grif')]));
    history.getPreviousSignups.and.returnValue(of({ seasonID: 2, seasonName: 'Fall 2025', timestamps: ['2025-08-01T00:00:00Z', '2025-08-03T00:00:00Z'] }));
    await render();
    expect(history.getPreviousSignups).toHaveBeenCalledWith({ seasonID: 3 });
    expect((fixture.nativeElement as HTMLElement).querySelector('section[aria-labelledby="signup-over-time"] app-chart')!.getAttribute('aria-label'))
      .toBe('Signups over 1 day since the first, 1 in all; Fall 2025 had 2');
  });

  it('draws no charts while nobody has signed up', async () => {
    await render();
    expect((fixture.nativeElement as HTMLElement).querySelector('.signup-charts')).toBeNull();
  });

  it("shows a player's region beside their name", async () => {
    api.getSignups.and.returnValue(of([signup('Grif', { region: 'Central North America' }), signup('Simmons')]));
    await render();

    expect(rows()[0][0]).toBe('Grif · Central North America');
    expect(rows()[1][0]).toBe('Simmons');
  });

  it('renders the signups once they arrive, without a manual detectChanges after them', async () => {
    const signups = new Subject<SignupResponseDto[]>();
    api.getSignups.and.returnValue(signups);
    // Not whenStable before the answer: a resource still loading keeps the app unstable
    fixture.detectChanges();

    signups.next([signup('Ana')]);
    signups.complete();
    await fixture.whenStable();

    expect(rows().map(r => r[0])).toEqual(['Ana']);
  });

  it('shows when each player signed up', async () => {
    api.getSignups.and.returnValue(of([signup('Ana')]));
    await render();
    expect(rows()[0][1]).toMatch(/^1\/7\/26, \d+:00\s[AP]M$/);
  });

  describe('for staff', () => {
    const buttons = () => Array.from((fixture.nativeElement as HTMLElement).querySelectorAll('button')).map(b => b.textContent!.trim());

    it('shows nobody else the controls or a column for them', async () => {
      api.getSignups.and.returnValue(of([signup('Ana')]));
      await render();
      expect(buttons()).not.toContain('Add a signup');
      expect(buttons()).not.toContain('Correct');
      expect(component.displayedColumns()).not.toContain('actions');
    });

    it('shows staff Add, Correct and Withdraw, for a season of the app\'s own', async () => {
      organizer.set(true);
      api.getSignups.and.returnValue(of([signup('Ana')]));
      await render();
      expect(buttons()).toEqual(jasmine.arrayContaining(['Add a signup', 'Correct', 'Withdraw']));
      expect(component.displayedColumns()).toContain('actions');
    });

    it('shows staff no controls for an imported season', async () => {
      organizer.set(true);
      summary = { isHistorical: true, hasEnded: true, signupCount: 1 };
      api.getSignups.and.returnValue(of([signup('Ana')]));
      await render();
      expect(buttons()).not.toContain('Add a signup');
      expect(buttons()).not.toContain('Correct');
      expect(component.displayedColumns()).not.toContain('actions');
    });

    it('opens the form empty to add, and filled with the player to correct, and reads the list again once saved', async () => {
      organizer.set(true);
      api.getSignups.and.returnValue(of([signup('Ana', { userID: 7 })]));
      const dialog = TestBed.inject(MatDialog);
      const open = spyOn(dialog, 'open').and.returnValue({ afterClosed: () => of({ playerNotice: '' }) } as never);
      await render();
      const calls = api.getSignups.calls.count();

      component.openForm(null);
      component.openForm(component.signUps()[0]);
      await render();

      expect(open.calls.argsFor(0)[0]).toBe(StaffSignupDialogComponent);
      expect(open.calls.argsFor(0)[1]!.data).toEqual({ seasonID: 3, player: null, signedUp: [7] });
      expect(open.calls.argsFor(1)[1]!.data).toEqual({ seasonID: 3, player: { userID: 7, name: 'Ana' }, signedUp: [7] });
      expect(api.getSignups.calls.count()).toBeGreaterThan(calls);
    });

    const chooses = (canSignUpAgain: boolean | undefined, reason: string | null = null) => spyOn(TestBed.inject(MatDialog), 'open').and.returnValue({ afterClosed: () => of(canSignUpAgain === undefined ? undefined : { canSignUpAgain, reason }) } as never);
    const result = (playerNotice = ''): StaffSignupResultDto => ({ playerNotice });

    it('asks which kind of withdrawal, then withdraws the signup with that choice and reads the list again', async () => {
      organizer.set(true);
      api.getSignups.and.returnValue(of([signup('Ana', { userID: 7 })]));
      api.withdrawSignupByStaff.and.returnValue(of(result('They were sent a Discord message.')));
      const open = chooses(false, 'Left the league');
      await render();
      const calls = api.getSignups.calls.count();

      component.withdraw(component.signUps()[0]);
      await render();

      expect(open.calls.argsFor(0)[0]).toBe(StaffWithdrawDialogComponent);
      expect(open.calls.argsFor(0)[1]!.data).toEqual({ playerName: 'Ana' });
      expect(api.withdrawSignupByStaff).toHaveBeenCalledOnceWith({ seasonID: 3, userID: 7, body: { canSignUpAgain: false, reason: 'Left the league' } });
      expect(api.getSignups.calls.count()).toBeGreaterThan(calls);
      expect((fixture.nativeElement as HTMLElement).querySelector('[role="status"]')!.textContent).toContain('They were sent a Discord message.');
    });

    it('withdraws nothing when the choice is canceled', async () => {
      organizer.set(true);
      api.getSignups.and.returnValue(of([signup('Ana', { userID: 7 })]));
      chooses(undefined);
      await render();

      component.withdraw(component.signUps()[0]);
      await render();

      expect(api.withdrawSignupByStaff).not.toHaveBeenCalled();
    });

    it('says why a withdrawal was refused', async () => {
      organizer.set(true);
      spyOn(console, 'error');
      api.getSignups.and.returnValue(of([signup('Ana', { userID: 7 })]));
      api.withdrawSignupByStaff.and.returnValue(throwError(() => new HttpErrorResponse({ status: 409, error: { detail: 'That player is on one of the season\'s teams: take them off the roster first, then withdraw their signup.' } })));
      chooses(true);
      await render();

      component.withdraw(component.signUps()[0]);
      await render();

      expect((fixture.nativeElement as HTMLElement).querySelector('[role="alert"]')!.textContent).toContain('take them off the roster first');
    });

    it("forgets a withdrawal's refusal and the notice, when the page moves to another season or a form opens", async () => {
      organizer.set(true);
      spyOn(console, 'error');
      api.getSignups.and.returnValue(of([signup('Ana', { userID: 7 })]));
      api.withdrawSignupByStaff.and.returnValue(throwError(() => new HttpErrorResponse({ status: 409, error: { detail: 'Take them off the roster first.' } })));
      const open = chooses(true);
      await render();
      const alert = () => (fixture.nativeElement as HTMLElement).querySelector('[role="alert"]');

      component.withdraw(component.signUps()[0]);
      await render();
      expect(alert()).not.toBeNull();
      open.and.returnValue({ afterClosed: () => of(false) } as never);
      component.openForm(null);
      await render();

      expect(alert()).toBeNull();
    });

    it('lists who cannot sign up again, for staff, and lets staff lift it without adding a signup', async () => {
      organizer.set(true);
      api.getSignups.and.returnValue(of([]));
      api.getWithdrawals.and.returnValue(of([{ userID: 8, personName: 'Bo', timestamp: '2026-01-08T19:00:00Z', reason: 'No show to two games' }]));
      api.allowSignupByStaff.and.returnValue(of(result('They have no Discord linked, so they were not told.')));
      await render();
      const el = fixture.nativeElement as HTMLElement;

      expect(el.textContent).toContain("Can't sign up again");
      expect(el.textContent).toContain('Bo');
      expect(el.textContent).toContain('No show to two games');
      Array.from(el.querySelectorAll('button')).find(b => b.textContent!.trim() === 'Allow')!.click();
      await render();

      expect(api.allowSignupByStaff).toHaveBeenCalledOnceWith({ seasonID: 3, userID: 8 });
      expect(el.querySelector('[role="status"]')!.textContent).toContain('no Discord linked');
    });

    it('shows nobody else the list of who cannot sign up again, and asks the server for none', async () => {
      api.getSignups.and.returnValue(of([]));
      await render();

      expect(api.getWithdrawals).not.toHaveBeenCalled();
      expect((fixture.nativeElement as HTMLElement).textContent).not.toContain("Can't sign up again");
    });
  });
});
