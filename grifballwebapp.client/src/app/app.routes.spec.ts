import { Route } from '@angular/router';
import { APP_ROUTES } from './app.routes';
import { HomeComponent } from './features/home/home.component';
import { SeasonComponent } from './features/league/season/season.component';
import { SignupsComponent } from './features/league/signups/signups.component';
import { SignupFormComponent } from './features/league/signupForm/signupForm.component';
import { DraftBoardComponent } from './features/draft/draftBoard/draftBoard.component';
import { SeasonTeamsComponent } from './features/league/season/seasonTeams/seasonTeams.component';
import { TeamComponent } from './features/league/season/team/team.component';
import { SeasonLeaderboardsComponent } from './features/league/season/seasonLeaderboards/seasonLeaderboards.component';
import { PlayerGradesComponent } from './features/league/season/playerGrades/playerGrades.component';
import { SeasonMatchComponent } from './features/matches/seasonMatch/seasonMatch.component';
import { MatchDetailsComponent } from './features/matches/matchDetails/matchDetails.component';
import { LoginComponent } from './features/account/login/login.component';
import { RegisterComponent } from './features/account/register/register.component';
import { VerifyComponent } from './features/players/verify/verify.component';
import { PasswordResetComponent } from './features/account/passwordReset/passwordReset.component';
import { SeasonManagerComponent } from './features/league/seasonManager/seasonManager.component';
import { SeasonEditComponent } from './features/league/seasonEdit/seasonEdit.component';
import { SeasonRulesComponent } from './features/league/seasonRules/seasonRules.component';
import { SeasonRulesEditComponent } from './features/league/seasonRulesEdit/seasonRulesEdit.component';
import { SeasonAvailabilityComponent } from './features/league/seasonEdit/seasonAvailability/seasonAvailability.component';
import { AwardVotingComponent } from './features/league/awardVoting/awardVoting.component';
import { SeasonAwardsEditComponent } from './features/league/seasonEdit/seasonAwardsEdit/seasonAwardsEdit.component';
import { SYSADMIN_TOOLS, SysAdminComponent } from './features/admin/sysAdmin/sysAdmin.component';
import { InfiniteClientComponent } from './features/admin/sysAdmin/infiniteClient/infiniteClient.component';
import { DatabaseBackupComponent } from './features/admin/sysAdmin/databaseBackup/databaseBackup.component';
import { UserManagementComponent } from './features/admin/userManagement/userManagement.component';
import { CreateUserComponent } from './features/admin/userManagement/createUser/createUser.component';
import { EditUserComponent } from './features/admin/userManagement/editUser/editUser.component';
import { MergeUserComponent } from './features/admin/userManagement/mergeUser/mergeUser.component';
import { GamertagClaimsComponent } from './features/admin/userManagement/gamertagClaims/gamertagClaims.component';
import { PastGamertagsComponent } from './features/admin/userManagement/pastGamertags/pastGamertags.component';
import { HistoricalImportComponent } from './features/admin/sysAdmin/historicalImport/historicalImport.component';
import { JobsComponent } from './features/admin/sysAdmin/jobs/jobs.component';
import { TelemetryComponent } from './features/admin/sysAdmin/telemetry/telemetry.component';
import { MergesComponent } from './features/admin/userManagement/merges/merges.component';
import { ProfileComponent } from './features/players/profile/profile.component';
import { XboxAccountComponent } from './features/players/xboxAccount/xboxAccount.component';
import { TeamHistoryComponent } from './features/league/teamHistory/teamHistory.component';
import { SeasonsComponent } from './features/league/seasons/seasons.component';
import { LeaderboardsComponent } from './features/players/leaderboards/leaderboards.component';
import { ChatComponent } from './features/chat/chat.component';
import { LateLeagueComponent } from './features/lateLeague/lateLeague.component';
import { LateLeagueEventComponent } from './features/lateLeague/lateLeagueEvent/lateLeagueEvent.component';
import { LateLeagueEventFormComponent } from './features/lateLeague/lateLeagueEventForm/lateLeagueEventForm.component';
import { ExcelComponent } from './features/admin/excel/excel.component';
import { CommissionerDashboardComponent } from './features/league/commissionerDashboard/commissionerDashboard.component';
import { SeasonTradesComponent } from './features/league/season/seasonTrades/seasonTrades.component';
import { WaitingTradesComponent } from './features/league/trades/waitingTrades/waitingTrades.component';
import { StatFlagsComponent } from './features/league/statFlags/statFlags.component';
import { AuditLogComponent } from './features/admin/auditLog/auditLog.component';
import { isSignedInGuard } from './core/auth/isSignedIn.guard';
import { isStaffGuard } from './core/auth/isStaff.guard';
import { isSysAdminGuard } from './core/auth/isSysAdmin.guard';
import { VodReviewComponent } from './features/league/vodReview/vodReview.component';
import { CourtModelsComponent } from './features/admin/courtModels/courtModels.component';
import { RescheduleRequestComponent } from './features/league/rescheduleRequest/rescheduleRequest.component';
import { NotFoundComponent } from './core/layout/notFound/notFound.component';
import { BlogListComponent } from './features/blog/blogList/blogList.component';
import { BlogPostComponent } from './features/blog/blogPost/blogPost.component';
import { BlogEditorComponent } from './features/blog/blogEditor/blogEditor.component';

// Walks `children` recursively so a redirect nested under a parent route isn't missed.
function flattenRoutes(routes: Route[]): Route[] {
  return routes.flatMap(route => route.children ? [route, ...flattenRoutes(route.children)] : [route]);
}

describe('APP_ROUTES', () => {
  it('should have routes defined', () => {
    expect(APP_ROUTES).toBeDefined();
    expect(APP_ROUTES.length).toBeGreaterThan(0);
  });

  it('should have home route at root path', () => {
    const homeRoute = APP_ROUTES.find(r => r.path === '');
    // No title of its own: the home page is titled after the site alone (shared/pageMeta.ts)
    expect(homeRoute?.title).toBeUndefined();
  });

  it('should have login route', () => {
    const loginRoute = APP_ROUTES.find(r => r.path === 'login');
    expect(loginRoute).toBeDefined();
    expect(loginRoute?.title).toBe('Login');
  });

  it('should have register route', () => {
    const registerRoute = APP_ROUTES.find(r => r.path === 'register');
    expect(registerRoute).toBeDefined();
    expect(registerRoute?.title).toBe('Register');
  });

  it('should have wildcard route for 404', () => {
    const notFoundRoute = APP_ROUTES.find(r => r.path === '**');
    expect(notFoundRoute).toBeDefined();
    expect(notFoundRoute?.title).toBe('Page Not Found');
  });

  it('should have season route with parameter', () => {
    const seasonRoute = APP_ROUTES.find(r => r.path === 'season/:seasonID');
    expect(seasonRoute).toBeDefined();
    expect(seasonRoute?.title).toBe('Season');
  });

  it('should have protected seasonManager route', () => {
    const seasonManagerRoute = APP_ROUTES.find(r => r.path === 'seasonManager');
    expect(seasonManagerRoute).toBeDefined();
    expect(seasonManagerRoute?.title).toBe('Season Manager');
    expect(seasonManagerRoute?.canActivate).toBeDefined();
    expect(seasonManagerRoute?.canActivate?.length).toBe(1);
  });

  it('has a guarded route for every card of the SysAdmin page', () => {
    for (const tool of SYSADMIN_TOOLS) {
      const route = APP_ROUTES.find(r => '/' + r.path === tool.path);
      expect(route).withContext(tool.path).toBeDefined();
      expect(route?.canActivate?.length).withContext(tool.path).toBe(1);
    }
  });

  it("has the sysadmins' SysAdmin page, guarded", () => {
    const route = APP_ROUTES.find(r => r.path === 'sysadmin');
    expect(route?.title).toBe('SysAdmin');
    expect(route?.canActivate?.length).toBe(1);
  });

  it('should have protected infiniteclient route', () => {
    const infiniteClientRoute = APP_ROUTES.find(r => r.path === 'infiniteclient');
    expect(infiniteClientRoute).toBeDefined();
    expect(infiniteClientRoute?.title).toBe('Infinite Client');
    expect(infiniteClientRoute?.canActivate).toBeDefined();
  });

  it('should have protected databasebackup route', () => {
    const backupRoute = APP_ROUTES.find(r => r.path === 'sysadmin/databasebackup');
    expect(backupRoute?.title).toBe('Database Backup');
    expect(backupRoute?.canActivate?.length).toBe(1);
  });

  it('should have protected usermanagement route', () => {
    const userManagementRoute = APP_ROUTES.find(r => r.path === 'usermanagement');
    expect(userManagementRoute).toBeDefined();
    expect(userManagementRoute?.title).toBe('User Management');
    expect(userManagementRoute?.canActivate).toBeDefined();
  });

  it('has the sysadmins\' gamertag claims page, guarded', () => {
    const claimsRoute = APP_ROUTES.find(r => r.path === 'usermanagement/claims');
    expect(claimsRoute?.title).toBe('Gamertag Claims');
    expect(claimsRoute?.canActivate?.length).toBe(1);
  });

  it("has the sysadmins' historical import page, guarded", () => {
    const route = APP_ROUTES.find(r => r.path === 'sysadmin/historicalimport');
    expect(route?.title).toBe('Historical Import');
    expect(route?.canActivate?.length).toBe(1);
  });

  it("has the sysadmins' jobs page, guarded", () => {
    const route = APP_ROUTES.find(r => r.path === 'sysadmin/jobs');
    expect(route?.title).toBe('Jobs');
    expect(route?.canActivate?.length).toBe(1);
  });

  it("has the sysadmins' telemetry page, guarded", () => {
    const route = APP_ROUTES.find(r => r.path === 'sysadmin/telemetry');
    expect(route?.title).toBe('Telemetry');
    expect(route?.canActivate?.length).toBe(1);
  });

  it("has the sysadmins' merges page, guarded", () => {
    const mergesRoute = APP_ROUTES.find(r => r.path === 'usermanagement/merges');
    expect(mergesRoute?.title).toBe('Merges');
    expect(mergesRoute?.canActivate?.length).toBe(1);
  });

  it("has the sysadmins' past gamertags page, guarded", () => {
    const pastGamertagsRoute = APP_ROUTES.find(r => r.path === 'usermanagement/pastgamertags');
    expect(pastGamertagsRoute?.title).toBe('Past Gamertags');
    expect(pastGamertagsRoute?.canActivate?.length).toBe(1);
  });

  it('should have commissioner-dashboard route with guard', () => {
    const commissionerRoute = APP_ROUTES.find(r => r.path === 'commissioner-dashboard');
    expect(commissionerRoute).toBeDefined();
    expect(commissionerRoute?.title).toBe('Commissioner Dashboard');
    expect(commissionerRoute?.canActivate).toBeDefined();
  });

  it('should have excel route with guard', () => {
    const excelRoute = APP_ROUTES.find(r => r.path === 'excel');
    expect(excelRoute).toBeDefined();
    expect(excelRoute?.title).toBe('Excel Exporter');
    expect(excelRoute?.canActivate).toBeDefined();
  });

  it('should have signups route', () => {
    const signupsRoute = APP_ROUTES.find(r => r.path === 'season/:seasonID/signups');
    expect(signupsRoute).toBeDefined();
    expect(signupsRoute?.title).toBe('Signups');
  });

  it('should have teams route', () => {
    const teamsRoute = APP_ROUTES.find(r => r.path === 'season/:seasonID/teams');
    expect(teamsRoute).toBeDefined();
    expect(teamsRoute?.title).toBe('Teams');
  });

  it('should have profile route with parameter', () => {
    const profileRoute = APP_ROUTES.find(r => r.path === 'profile/:userID');
    expect(profileRoute).toBeDefined();
    expect(profileRoute?.title).toBe('User Profile');
  });

  it('has the seasons and leaderboards pages', () => {
    expect(APP_ROUTES.find(r => r.path === 'seasons')?.title).toBe('Seasons');
    expect(APP_ROUTES.find(r => r.path === 'leaderboards')?.title).toBe('Leaderboards');
  });

  it('has no redirects: links point at the real routes', () => {
    expect(flattenRoutes(APP_ROUTES).filter(r => r.redirectTo).map(r => r.path)).toEqual([]);
  });

  it('has no separate pages for historical seasons, teams or gamertags', () => {
    expect(APP_ROUTES.map(r => r.path).filter(p => p?.startsWith('archive/') || p?.startsWith('player/'))).toEqual([]);
  });

  it('should have all routes with lazy loading', () => {
    const routesWithComponents = APP_ROUTES.filter(r => r.path !== '**');
    routesWithComponents.forEach(route => {
      expect(route.loadComponent).toBeDefined();
    });
  });

  it('should have seasonEdit route with guard', () => {
    const seasonEditRoute = APP_ROUTES.find(r => r.path === 'seasonEdit/:seasonID');
    expect(seasonEditRoute).toBeDefined();
    expect(seasonEditRoute?.canActivate).toBeDefined();
  });

  it('should have reschedule-request route', () => {
    const rescheduleRoute = APP_ROUTES.find(r => r.path === 'reschedule-request/:seasonMatchID');
    expect(rescheduleRoute).toBeDefined();
    expect(rescheduleRoute?.title).toBe('Request Reschedule');
  });
});

describe('APP_ROUTES lazy loading', () => {
  // Each route lazily imports its page. Resolving every loader catches broken import paths
  // without having to start the whole Angular application or a router.
  const expected: Record<string, unknown> = {
    '': HomeComponent,
    'season/:seasonID': SeasonComponent,
    'season/:seasonID/signups': SignupsComponent,
    'season/:seasonID/vote': AwardVotingComponent,
    'season/:seasonID/signupForm': SignupFormComponent,
    'season/:seasonID/teams': SeasonTeamsComponent,
    'season/:seasonID/draft': DraftBoardComponent,
    'season/:seasonID/team/:teamID': TeamComponent,
    'season/:seasonID/leaderboards': SeasonLeaderboardsComponent,
    'season/:seasonID/playergrades': PlayerGradesComponent,
    'season/:seasonID/rules': SeasonRulesComponent,
    'seasonmatch/:seasonMatchID': SeasonMatchComponent,
    'match/:matchID': MatchDetailsComponent,
    'login': LoginComponent,
    'verify': VerifyComponent,
    'register': RegisterComponent,
    'reset-password': PasswordResetComponent,
    'seasonManager': SeasonManagerComponent,
    'seasonEdit/:seasonID': SeasonEditComponent,
    'seasonAvailability/:seasonID': SeasonAvailabilityComponent,
    'seasonAwardsEdit/:seasonID': SeasonAwardsEditComponent,
    'seasonRulesEdit/:seasonID': SeasonRulesEditComponent,
    'sysadmin': SysAdminComponent,
    'sysadmin/historicalimport': HistoricalImportComponent,
    'sysadmin/jobs': JobsComponent,
    'sysadmin/telemetry': TelemetryComponent,
    'infiniteclient': InfiniteClientComponent,
    'sysadmin/databasebackup': DatabaseBackupComponent,
    'usermanagement': UserManagementComponent,
    'usermanagement/createuser': CreateUserComponent,
    'usermanagement/edituser/:userID': EditUserComponent,
    'usermanagement/mergeuser': MergeUserComponent,
    'usermanagement/mergeuser/:fromInput': MergeUserComponent,
    'usermanagement/mergeuser/:fromInput/:toInput': MergeUserComponent,
    'usermanagement/claims': GamertagClaimsComponent,
    'usermanagement/merges': MergesComponent,
    'usermanagement/pastgamertags': PastGamertagsComponent,
    'profile/:userID': ProfileComponent,
    'xbox/:xuid': XboxAccountComponent,
    'history/team/:teamID': TeamHistoryComponent,
    'seasons': SeasonsComponent,
    'leaderboards': LeaderboardsComponent,
    'late-league': LateLeagueComponent,
    'late-league/:matchmakingSeasonID': LateLeagueComponent,
    'late-league/events/new': LateLeagueEventFormComponent,
    'late-league/events/:eventID': LateLeagueEventComponent,
    'late-league/events/:eventID/edit': LateLeagueEventFormComponent,
    'blog': BlogListComponent,
    'blog/new': BlogEditorComponent,
    'blog/:blogPostID': BlogPostComponent,
    'blog/:blogPostID/edit': BlogEditorComponent,
    'chat': ChatComponent,
    'excel': ExcelComponent,
    'excel/:inputSpreadsheetId/:inputSheetName': ExcelComponent,
    'commissioner-dashboard': CommissionerDashboardComponent,
    'stat-flags': StatFlagsComponent,
    'trades': WaitingTradesComponent,
    'season/:seasonID/trades': SeasonTradesComponent,
    'audit-log': AuditLogComponent,
    'court-models': CourtModelsComponent,
    'vod-review': VodReviewComponent,
    'reschedule-request/:seasonMatchID': RescheduleRequestComponent,
    '**': NotFoundComponent,
  };

  it('covers every route in the table above', () => {
    const byName = (a: string, b: string) => a.localeCompare(b);
    expect(APP_ROUTES.map(r => r.path!).sort(byName)).toEqual(Object.keys(expected).sort(byName));
  });

  for (const [path, component] of Object.entries(expected)) {
    it(`'${path}' lazily loads its component`, async () => {
      const route = APP_ROUTES.find(r => r.path === path)!;
      const loaded = await (route.loadComponent as () => Promise<unknown>)();
      expect(loaded).toBe(component);
    });
  }

  it("puts court models in the sysadmins' area and VOD review in the commissioners', guarded alike", () => {
    const route = (path: string) => APP_ROUTES.find(r => r.path === path)!;
    expect(route('court-models').canActivate).toEqual([isSysAdminGuard]);
    expect(route('court-models').data).toEqual({ staffArea: 'sysadmin' });
    expect(route('vod-review').canActivate).toEqual([isStaffGuard]);
    expect(route('vod-review').data).toEqual({ staffArea: 'commissioner' });
  });

  it('asks the rules editor whether it may be left', () => {
    const guard = APP_ROUTES.find(r => r.path === 'seasonRulesEdit/:seasonID')!.canDeactivate![0] as (editor: { canLeave(): boolean }) => boolean;

    expect([guard({ canLeave: () => true }), guard({ canLeave: () => false })]).toEqual([true, false]);
  });

  it('guards every admin and organizer page, and those of use only to someone signed in', () => {
    const guarded = APP_ROUTES.filter(r => r.canActivate?.length).map(r => r.path);
    expect(guarded).toEqual(jasmine.arrayWithExactContents([
      'seasonManager', 'seasonEdit/:seasonID', 'seasonAvailability/:seasonID', 'seasonRulesEdit/:seasonID', 'seasonAwardsEdit/:seasonID',
      'sysadmin', 'sysadmin/historicalimport', 'sysadmin/jobs', 'sysadmin/telemetry', 'infiniteclient', 'sysadmin/databasebackup',
      'usermanagement', 'usermanagement/createuser',
      'usermanagement/edituser/:userID', 'usermanagement/mergeuser',
      'usermanagement/mergeuser/:fromInput', 'usermanagement/mergeuser/:fromInput/:toInput', 'usermanagement/claims',
      'usermanagement/merges', 'usermanagement/pastgamertags', 'excel', 'excel/:inputSpreadsheetId/:inputSheetName', 'commissioner-dashboard',
      'stat-flags', 'trades', 'audit-log', 'court-models', 'vod-review', 'late-league/events/new', 'late-league/events/:eventID/edit', 'blog/new', 'blog/:blogPostID/edit',
      'season/:seasonID/signupForm', 'reschedule-request/:seasonMatchID',
    ]));
    expect(APP_ROUTES.find(r => r.path === 'season/:seasonID/signupForm')!.canActivate).toEqual([isSignedInGuard]);
    expect(APP_ROUTES.find(r => r.path === 'reschedule-request/:seasonMatchID')!.canActivate).toEqual([isSignedInGuard]);
  });
});

describe('APP_ROUTES blog editor', () => {
  it('lets the editor say whether it may be left', () => {
    for (const path of ['blog/new', 'blog/:blogPostID/edit']) {
      const [guard] = APP_ROUTES.find(r => r.path === path)!.canDeactivate as ((editor: { canLeave(): boolean }) => boolean)[];

      expect(guard({ canLeave: () => false })).toBeFalse();
      expect(guard({ canLeave: () => true })).toBeTrue();
    }
  });
});
