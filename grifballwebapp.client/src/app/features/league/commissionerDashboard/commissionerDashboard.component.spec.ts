import { ComponentFixture, TestBed } from '@angular/core/testing';
import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { MatDialog, MatDialogRef } from '@angular/material/dialog';
import { provideRouter, Router } from '@angular/router';
import { of, Subject } from 'rxjs';

import { CommissionerDashboardComponent, CommissionerDashboardDto, RescheduleDto } from './commissionerDashboard.component';
import type { SeasonDashboardDto } from '@api/models';
import { chooseOption } from '@shared/testing/matSelect';
import { noMaterialAnimations } from '@shared/testing/noMaterialAnimations';

/** A dashboard with nothing on it: no season, nothing waiting. */
const emptyDashboard: CommissionerDashboardDto = {
  seasons: [], season: null, attention: [], pendingReschedules: [], overdueMatches: [], seasonsNotPublicBySignups: [], recentActions: [],
  summary: { pendingRescheduleCount: 0, waitingTradeCount: 0, overdueMatchCount: 0, criticalOverdueCount: 0, seasonsNotPublicBySignupsCount: 0, openStatFlagCount: 0 },
};

const season: SeasonDashboardDto = {
  seasonID: 12, seasonName: 'Winter', stage: 'Drafting', nextLabel: 'Season starts', nextAt: '2027-01-05T00:00:00Z', signupCount: 24, willCaptainCount: 5,
  teamCount: 4, matchCount: 10, decidedMatchCount: 3,
  checklist: [
    { title: 'Captains locked', done: true, detail: null, link: '/season/12/draft', optional: false },
    { title: 'Everyone who signed up is on a team', done: false, detail: '3 without a team', link: '/season/12/draft', optional: false },
    { title: 'Rules published', done: false, detail: null, link: '/seasonRulesEdit/12', optional: true },
  ],
  shortTeams: [],
  rosterChanges: [],
};

describe('CommissionerDashboardComponent', () => {
  let component: CommissionerDashboardComponent;
  let fixture: ComponentFixture<CommissionerDashboardComponent>;
  let httpTestingController: HttpTestingController;
  let mockDialog: jasmine.SpyObj<MatDialog>;
  let mockDialogRef: jasmine.SpyObj<MatDialogRef<unknown>>;

  beforeEach(async () => {
    mockDialogRef = jasmine.createSpyObj('MatDialogRef', ['afterClosed']);
    mockDialogRef.afterClosed.and.returnValue(of(null));
    
    // Create a proper mock with _openedDialogs property
    mockDialog = jasmine.createSpyObj('MatDialog', ['open']);
    mockDialog.open.and.returnValue(mockDialogRef);
    Object.defineProperty(mockDialog, '_openedDialogs', {
      value: [],
      writable: true
    });

    await TestBed.configureTestingModule({
      imports: [
        CommissionerDashboardComponent,
      ],
      providers: [
        provideHttpClient(),
        provideHttpClientTesting(),
        noMaterialAnimations,
        { provide: MatDialog, useValue: mockDialog },
        provideRouter([]),
      ]
    }).compileComponents();

    fixture = TestBed.createComponent(CommissionerDashboardComponent);
    component = fixture.componentInstance;
    httpTestingController = TestBed.inject(HttpTestingController);
  });

  afterEach(() => {
    httpTestingController.verify();
  });

  it('should create', () => {
    expect(component).toBeTruthy();
  });

  it('should initialize with loading state', () => {
    expect(component.loading()).toBeTruthy();
    expect(component.dashboardData()).toBeNull();
    expect(component.error()).toBeNull();
  });

  it('should have correct displayed columns for tables', () => {
    expect(component.rescheduleDisplayedColumns).toEqual([
      'match', 'originalTime', 'newTime', 'requestedBy', 'reason', 'requestedAt', 'process', 'thread'
    ]);
    expect(component.overdueDisplayedColumns).toEqual([
      'match', 'scheduledTime', 'hoursOverdue', 'severity'
    ]);
  });

  it('should load dashboard data on init', () => {
    const mockDashboardData: CommissionerDashboardDto = {
      ...emptyDashboard,
      summary: {
        pendingRescheduleCount: 2, waitingTradeCount: 0,
        overdueMatchCount: 1,
        criticalOverdueCount: 0,
        seasonsNotPublicBySignupsCount: 0,
        openStatFlagCount: 0
      },
      pendingReschedules: [
        {
          matchRescheduleID: 1,
          seasonMatchID: 101,
          homeCaptain: 'Captain1',
          awayCaptain: 'Captain2',
          originalScheduledTime: '2024-01-15T20:00:00Z',
          newScheduledTime: '2024-01-16T21:00:00Z',
          requestedByGamertag: 'Player1',
          requestedByUserID: null,
          reason: 'Schedule conflict',
          requestedAt: '2024-01-14T10:00:00Z',
          status: 'Pending',
          discordThreadID: null,
          canApprove: true,
          whyNotApprovable: null,
        }
      ],
      overdueMatches: [
        {
          seasonMatchID: 201,
          homeCaptain: 'Captain3',
          awayCaptain: 'Captain4',
          scheduledTime: '2024-01-10T19:00:00Z',
          hoursOverdue: 48
        }
      ]
    };

    component.ngOnInit();

    const req = httpTestingController.expectOne('/api/commissioner-dashboard');
    expect(req.request.method).toBe('GET');
    req.flush(mockDashboardData);

    expect(component.loading()).toBeFalsy();
    expect(component.dashboardData()).toEqual(mockDashboardData);
    expect(component.error()).toBeNull();
  });

  it('should handle error when loading dashboard data', () => {
    component.ngOnInit();

    const req = httpTestingController.expectOne('/api/commissioner-dashboard');
    req.flush('Error loading data', { status: 500, statusText: 'Internal Server Error' });

    expect(component.loading()).toBeFalsy();
    expect(component.dashboardData()).toBeNull();
    expect(component.error()).toBe('Failed to load dashboard data');
  });

  it('should format datetime correctly', () => {
    const testDate = '2024-01-15T20:30:00Z';
    const result = component.formatDateTime(testDate);
    
    // The exact format depends on the DateTime implementation,
    // but we can check that it returns a non-empty string
    expect(result).toBeTruthy();
    expect(typeof result).toBe('string');
  });

  it('should handle undefined datetime', () => {
    const result = component.formatDateTime();
    expect(result).toBe('Not scheduled');
  });

  it('should get correct overdue severity levels', () => {
    expect(component.getOverdueSeverity(12)).toBe('normal');
    expect(component.getOverdueSeverity(30)).toBe('normal');
    expect(component.getOverdueSeverity(50)).toBe('warning');
    expect(component.getOverdueSeverity(80)).toBe('critical');
  });

  it('should get correct overdue severity colors', () => {
    expect(component.getOverdueSeverityColor(12)).toBe('primary');
    expect(component.getOverdueSeverityColor(30)).toBe('primary');
    expect(component.getOverdueSeverityColor(50)).toBe('accent');
    expect(component.getOverdueSeverityColor(80)).toBe('warn');
  });

  it('should open process reschedule dialog', () => {
    const mockReschedule: RescheduleDto = {
      matchRescheduleID: 1,
      seasonMatchID: 101,
      homeCaptain: 'Captain1',
      awayCaptain: 'Captain2',
      originalScheduledTime: '2024-01-15T20:00:00Z',
      newScheduledTime: '2024-01-16T21:00:00Z',
      requestedByGamertag: 'Player1',
      requestedByUserID: null,
      reason: 'Schedule conflict',
      requestedAt: '2024-01-14T10:00:00Z',
      status: 'Pending',
      discordThreadID: null,
      canApprove: true,
      whyNotApprovable: null,
    };

    // Spy on the dialog's open method directly
    spyOn(component['dialog'], 'open').and.returnValue(mockDialogRef);

    component.openProcessRescheduleDialog(mockReschedule);

    expect(component['dialog'].open).toHaveBeenCalled();
  });

  it('should create discord thread', () => {
    const mockReschedule: RescheduleDto = {
      matchRescheduleID: 1,
      seasonMatchID: 101,
      homeCaptain: 'Captain1',
      awayCaptain: 'Captain2',
      originalScheduledTime: '2024-01-15T20:00:00Z',
      newScheduledTime: '2024-01-16T21:00:00Z',
      requestedByGamertag: 'Player1',
      requestedByUserID: null,
      reason: 'Schedule conflict',
      requestedAt: '2024-01-14T10:00:00Z',
      status: 'Pending',
      discordThreadID: null,
      canApprove: true,
      whyNotApprovable: null,
    };

    component.createDiscordThread(mockReschedule);

    const req = httpTestingController.expectOne(`/api/reschedules/${mockReschedule.matchRescheduleID}/discord-thread`);
    expect(req.request.method).toBe('POST');
    req.flush({});
    
    // After the POST completes, the component calls loadDashboardData()
    const refreshReq = httpTestingController.expectOne('/api/commissioner-dashboard');
    refreshReq.flush(emptyDashboard);
  });

  describe('reschedule actions', () => {
    const reschedule = { matchRescheduleID: 4, seasonMatchID: 40, homeCaptain: 'A', awayCaptain: 'B',
      reason: 'r', requestedByGamertag: 'p', requestedAt: '2024-01-01T00:00:00Z', status: 'Pending', canApprove: true } as RescheduleDto;

    it('reloads the dashboard after the dialog reports a processed request', () => {
      const ref = jasmine.createSpyObj('MatDialogRef', ['afterClosed']);
      ref.afterClosed.and.returnValue(of(true));
      spyOn(component['dialog'], 'open').and.returnValue(ref);

      component.openProcessRescheduleDialog(reschedule);

      expect(component['dialog'].open).toHaveBeenCalledWith(jasmine.any(Function), { width: '600px', data: reschedule });
      httpTestingController.expectOne('/api/commissioner-dashboard').flush(emptyDashboard);
    });

    it('does not reload when the dialog is canceled', () => {
      const ref = jasmine.createSpyObj('MatDialogRef', ['afterClosed']);
      ref.afterClosed.and.returnValue(of(false));
      spyOn(component['dialog'], 'open').and.returnValue(ref);

      component.openProcessRescheduleDialog(reschedule);
      expect(ref.afterClosed).toHaveBeenCalled();
      httpTestingController.expectNone('/api/commissioner-dashboard');
    });

    it('still reloads and logs when creating the Discord thread fails', () => {
      const err = spyOn(console, 'error');
      component.createDiscordThread(reschedule);
      httpTestingController.expectOne('/api/reschedules/4/discord-thread').flush('x', { status: 500, statusText: 'Server Error' });

      httpTestingController.expectOne('/api/commissioner-dashboard').flush(emptyDashboard);
      expect(err).toHaveBeenCalledWith('Failed to create the Discord thread', jasmine.anything());
    });
  });

  it('renders the dashboard once it arrives, without a manual detectChanges', async () => {
    await fixture.whenStable();
    expect((fixture.nativeElement as HTMLElement).textContent).toContain('Loading dashboard data…');

    httpTestingController.expectOne('/api/commissioner-dashboard').flush({ ...emptyDashboard, season, seasons: [season] });
    await fixture.whenStable();

    const text = (fixture.nativeElement as HTMLElement).textContent!;
    expect(text).not.toContain('Loading dashboard data…');
    expect((fixture.nativeElement as HTMLElement).querySelector('.metric-value')?.textContent?.trim()).toBe('24');
  });

  it('links each overdue match to its match page and marks how late it is', async () => {
    await fixture.whenStable();
    httpTestingController.expectOne('/api/commissioner-dashboard').flush({
      ...emptyDashboard,
      overdueMatches: [{ seasonMatchID: 33, homeCaptain: 'A', awayCaptain: 'B', scheduledTime: '2026-10-27T00:30:00Z', hoursOverdue: 80 }],
    });
    await fixture.whenStable();
    (Array.from((fixture.nativeElement as HTMLElement).querySelectorAll<HTMLElement>('[role="tab"]'))[1]).click();
    await fixture.whenStable();

    const el = fixture.nativeElement as HTMLElement;
    expect(el.querySelector('a.cd-match')!.getAttribute('href')).toBe('/seasonmatch/33');
    expect(el.querySelector('.cd-severity')!.getAttribute('data-severity')).toBe('critical');
  });

  it('shows the error once the request fails, without a manual detectChanges', async () => {
    spyOn(console, 'error');
    await fixture.whenStable();
    httpTestingController.expectOne('/api/commissioner-dashboard').flush('x', { status: 500, statusText: 'Server Error' });
    await fixture.whenStable();

    expect((fixture.nativeElement as HTMLElement).textContent).toContain('Failed to load dashboard data');
  });

  it('offers only Reject, and says why, for a request whose match can no longer move', async () => {
    const base = { seasonMatchID: 40, homeCaptain: 'A', awayCaptain: 'B', reason: 'r', requestedByGamertag: 'p', requestedByUserID: null,
      requestedAt: '2024-01-01T00:00:00Z', status: 'Pending' as const, originalScheduledTime: null, newScheduledTime: null, discordThreadID: null };
    const decided: RescheduleDto = { ...base, matchRescheduleID: 7, canApprove: false, whyNotApprovable: 'This match already has a result.' };
    const open: RescheduleDto = { ...base, matchRescheduleID: 8, canApprove: true, whyNotApprovable: null };
    await fixture.whenStable();
    httpTestingController.expectOne('/api/commissioner-dashboard').flush({
      ...emptyDashboard, pendingReschedules: [decided, open],
    });
    await fixture.whenStable();

    const rows = Array.from((fixture.nativeElement as HTMLElement).querySelectorAll<HTMLElement>('mat-row'));
    const decidedButton = rows[0].querySelector<HTMLButtonElement>('.mat-column-process button')!;
    const why = rows[0].querySelector('#cd-why-7')!;
    expect(decidedButton.textContent).toContain('Reject');
    expect(decidedButton.textContent).not.toContain('Process');
    expect(decidedButton.getAttribute('aria-describedby')).toBe('cd-why-7');
    expect(why.textContent).toContain('This match already has a result.');
    expect(rows[1].querySelector('.mat-column-process button')!.textContent).toContain('Process');
    expect(rows[1].querySelector('.cd-why')).toBeNull();

    spyOn(component['dialog'], 'open').and.returnValue(mockDialogRef);
    decidedButton.click();
    expect(component['dialog'].open).toHaveBeenCalledWith(jasmine.any(Function), { width: '600px', data: decided });
  });

  const show = async (data: Partial<CommissionerDashboardDto>) => {
    await fixture.whenStable();
    httpTestingController.expectOne('/api/commissioner-dashboard').flush({ ...emptyDashboard, ...data });
    await fixture.whenStable();
    return fixture.nativeElement as HTMLElement;
  };

  it("shows the season's stage and what comes next, with its checklist linked to where each is done", async () => {
    const el = await show({ season, seasons: [season] });

    expect(el.querySelector('.cd-season__head')!.textContent).toContain('Draft');
    expect(el.querySelector('.cd-season__head')!.textContent).toContain('Season starts');
    const checks = Array.from(el.querySelectorAll<HTMLAnchorElement>('.cd-check'));
    expect(checks.map(c => c.classList.contains('cd-check--done'))).toEqual([true, false, false]);
    expect(checks[1].textContent).toContain('3 without a team');
    expect(checks[2].textContent).toContain('Rules published · optional');
    expect(checks[2].textContent).not.toContain('to do');
    expect(checks[1].getAttribute('href')).toBe('/season/12/draft');
  });

  it('offers to create the first season when there is none', async () => {
    const el = await show({});

    expect(el.querySelector('a[href="/seasonEdit/0"]')).not.toBeNull();
    expect(el.querySelector('mat-select')).toBeNull();
    expect(el.textContent).toContain('Nothing is waiting for you.');
    expect(el.textContent).toContain('No changes yet.');
  });

  it('lists what waits for staff, each linked, and brings its own lists into view', async () => {
    const el = await show({ attention: [
      { severity: 'Urgent', title: '1 match over 3 days overdue', link: '/commissioner-dashboard?seasonID=12&list=overdue' },
      { severity: 'Normal', title: '2 stat flags to check', link: '/stat-flags' },
    ] });
    const items = Array.from(el.querySelectorAll<HTMLAnchorElement>('.cd-attention'));

    expect(items.map(a => a.getAttribute('href'))).toEqual(['/commissioner-dashboard?seasonID=12&list=overdue', '/stat-flags']);
    expect(items.map(a => a.querySelector('.cd-urgent') !== null)).toEqual([true, false]);
    const scroll = spyOn(el.querySelector('mat-tab-group')!, 'scrollIntoView');
    component.showLists('/stat-flags');
    expect(scroll).not.toHaveBeenCalled();
    component.showLists('/commissioner-dashboard?list=overdue');
    expect(scroll).toHaveBeenCalled();
  });

  it("shows staff's latest changes, linked when they have a page", async () => {
    const el = await show({ recentActions: [
      { staffActionID: 2, occurredAt: '2026-12-28T00:00:00Z', actorUserID: 7, actorName: 'Grif', action: 'Season edited', summary: 'Winter', link: '/season/12' },
      { staffActionID: 1, occurredAt: '2026-12-27T00:00:00Z', actorUserID: 8, actorName: null, action: 'User changed', summary: 'Sarge', link: null },
    ] });
    const rows = Array.from(el.querySelectorAll('.cd-recent'));

    expect(rows[0].querySelector('a')!.getAttribute('href')).toBe('/season/12');
    expect(rows[1].querySelector('a')).toBeNull();
    expect(rows[1].textContent).toContain('User 8');
  });

  it("shows the season's short teams and its latest roster changes", async () => {
    const el = await show({ season: { ...season,
      shortTeams: [{ teamID: 4, teamName: 'Reds', playerCount: 3, missing: 1 }],
      rosterChanges: [
        { teamID: 4, teamName: 'Reds', userID: 9, gamertag: 'Tucker', at: '2026-12-28T00:00:00Z', joinedBy: null, leftBecause: 'QuitSeasonEarly' },
        { teamID: 5, teamName: 'Blues', userID: 10, gamertag: 'Sarge', at: '2026-12-27T00:00:00Z', joinedBy: 'Traded', leftBecause: null },
      ] } });

    const short = el.querySelector('[aria-labelledby="cd-short-title"] a')!;
    expect(short.getAttribute('href')).toBe('/season/12/team/4');
    expect(short.textContent).toContain('3 players, 1 short');
    const changes = Array.from(el.querySelectorAll('[aria-labelledby="cd-roster-title"] li'));
    expect(changes.map(li => li.querySelector('.cd-roster-change')!.textContent!.trim())).toEqual(['Tucker left: quit the season early', 'Sarge joined by a trade']);
    expect(changes[1].querySelector('a')!.getAttribute('href')).toBe('/season/12/team/5');
  });

  it('has neither for a season without them', async () => {
    const el = await show({ season });

    expect(el.querySelector('#cd-short-title')).toBeNull();
    expect(el.querySelector('#cd-roster-title')).toBeNull();
  });

  it('puts the season picked, and the list opened, in the URL', async () => {
    const other = { seasonID: 13, seasonName: 'Spring' };
    const el = await show({ season, seasons: [other, season] });
    const navigate = spyOn(TestBed.inject(Router), 'navigate').and.resolveTo(true);

    chooseOption(fixture, el.querySelector('mat-select')!, 'Spring');
    expect(navigate).toHaveBeenCalledWith([], { queryParams: { seasonID: 13 }, queryParamsHandling: 'merge' });
    component.openList(1);
    expect(navigate).toHaveBeenCalledWith([], { queryParams: { list: 'overdue' }, queryParamsHandling: 'merge', replaceUrl: true });
    navigate.calls.reset();
    component.openList(0);
    expect(navigate).not.toHaveBeenCalled();
  });

  it('loads the season in the URL, and again when it changes', async () => {
    fixture.componentRef.setInput('seasonID', '12');
    fixture.componentRef.setInput('list', 'overdue');
    await fixture.whenStable();
    httpTestingController.expectOne('/api/commissioner-dashboard?seasonID=12').flush({ ...emptyDashboard, season, seasons: [season] });
    await fixture.whenStable();
    expect(component.openTab()).toBe(1);

    fixture.componentRef.setInput('seasonID', '13');
    await fixture.whenStable();
    httpTestingController.expectOne('/api/commissioner-dashboard?seasonID=13').flush(emptyDashboard);
  });

  it('stops listening to the dialog once destroyed', () => {
    const closed = new Subject<boolean>();
    const ref = jasmine.createSpyObj('MatDialogRef', ['afterClosed']);
    ref.afterClosed.and.returnValue(closed);
    spyOn(component['dialog'], 'open').and.returnValue(ref);
    component.openProcessRescheduleDialog({ matchRescheduleID: 1 } as RescheduleDto);
    expect(closed.observed).toBeTrue();

    fixture.destroy();

    expect(closed.observed).toBeFalse();
  });
});
