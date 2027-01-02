import { Routes } from '@angular/router';
import { isBlogWriterGuard } from './core/auth/isBlogWriter.guard';
import type { StaffArea } from './core/layout/staffNav/staffNav.component';
import { isStaffGuard } from './core/auth/isStaff.guard';
import { isSysAdminGuard } from './core/auth/isSysAdmin.guard';
import { isSignedInGuard } from './core/auth/isSignedIn.guard';

/** Which of the staff's areas a page is in: the app shows that area's menu beside it (AppComponent.staffArea). */
const COMMISSIONER_AREA: { staffArea: StaffArea } = { staffArea: 'commissioner' };
const SYSADMIN_AREA: { staffArea: StaffArea } = { staffArea: 'sysadmin' };

export const APP_ROUTES: Routes = [
  {
    path: '',
    loadComponent: () => import('./features/home/home.component').then(c => c.HomeComponent),
    // No title: the home page is titled after the site alone (shared/pageMeta.ts)
  },
  {
    path: 'season/:seasonID',
    loadComponent: () => import('./features/league/season/season.component').then(m => m.SeasonComponent),
    title: 'Season'
  },
  {
    path: 'season/:seasonID/signups',
    loadComponent: () => import('./features/league/signups/signups.component').then(m => m.SignupsComponent),
    title: 'Signups'
  },
  {
    path: 'season/:seasonID/signupForm',
    loadComponent: () => import('./features/league/signupForm/signupForm.component').then(m => m.SignupFormComponent),
    title: 'Signup Form',
    canActivate: [isSignedInGuard]
  },
  {
    path: 'season/:seasonID/vote',
    loadComponent: () => import('./features/league/awardVoting/awardVoting.component').then(m => m.AwardVotingComponent),
    title: 'Vote on the Awards'
  },
  {
    path: 'season/:seasonID/teams',
    loadComponent: () => import('./features/league/season/seasonTeams/seasonTeams.component').then(m => m.SeasonTeamsComponent),
    title: 'Teams'
  },
  {
    path: 'season/:seasonID/trades',
    loadComponent: () => import('./features/league/season/seasonTrades/seasonTrades.component').then(m => m.SeasonTradesComponent),
    title: 'Trades'
  },
  {
    path: 'season/:seasonID/draft',
    loadComponent: () => import('./features/draft/draftBoard/draftBoard.component').then(m => m.DraftBoardComponent),
    title: 'Draft Board'
  },
  {
    path: 'season/:seasonID/team/:teamID',
    loadComponent: () => import('./features/league/season/team/team.component').then(m => m.TeamComponent),
    title: 'Team'
  },
  {
    path: 'season/:seasonID/leaderboards',
    loadComponent: () => import('./features/league/season/seasonLeaderboards/seasonLeaderboards.component').then(m => m.SeasonLeaderboardsComponent),
    title: 'Leaderboards'
  },
  {
    path: 'season/:seasonID/rules',
    loadComponent: () => import('./features/league/seasonRules/seasonRules.component').then(m => m.SeasonRulesComponent),
    title: 'Season Rules'
  },
  {
    path: 'season/:seasonID/playergrades',
    loadComponent: () => import('./features/league/season/playerGrades/playerGrades.component').then(m => m.PlayerGradesComponent),
    title: 'Player Grades'
  },
  {
    path: 'seasonmatch/:seasonMatchID',
    loadComponent: () => import('./features/matches/seasonMatch/seasonMatch.component').then(m => m.SeasonMatchComponent),
    title: 'Season Match'
  },
  {
    path: 'match/:matchID',
    loadComponent: () => import('./features/matches/matchDetails/matchDetails.component').then(m => m.MatchDetailsComponent),
    title: 'Match Details'
  },
  {
    path: 'login',
    loadComponent: () => import('./features/account/login/login.component').then(m => m.LoginComponent),
    title: 'Login'
  },
  {
    path: 'verify',
    loadComponent: () => import('./features/players/verify/verify.component').then(m => m.VerifyComponent),
    title: 'Verify your gamertag'
  },
  {
    path: 'register',
    loadComponent: () => import('./features/account/register/register.component').then(m => m.RegisterComponent),
    title: 'Register'
  },
  {
    path: 'reset-password',
    loadComponent: () => import('./features/account/passwordReset/passwordReset.component').then(m => m.PasswordResetComponent),
    title: 'Reset Password'
  },
  {
    path: 'seasonManager',
    loadComponent: () => import('./features/league/seasonManager/seasonManager.component').then(m => m.SeasonManagerComponent),
    title: 'Season Manager',
    canActivate: [isStaffGuard],
    data: COMMISSIONER_AREA
  },
  {
    path: 'seasonEdit/:seasonID',
    loadComponent: () => import('./features/league/seasonEdit/seasonEdit.component').then(m => m.SeasonEditComponent),
    title: 'Season Edit',
    canActivate: [isStaffGuard],
    data: COMMISSIONER_AREA
  },
  {
    path: 'seasonAvailability/:seasonID',
    loadComponent: () => import('./features/league/seasonEdit/seasonAvailability/seasonAvailability.component').then(m => m.SeasonAvailabilityComponent),
    title: 'Season Availability',
    canActivate: [isStaffGuard],
    data: COMMISSIONER_AREA
  },
  {
    path: 'seasonAwardsEdit/:seasonID',
    loadComponent: () => import('./features/league/seasonEdit/seasonAwardsEdit/seasonAwardsEdit.component').then(m => m.SeasonAwardsEditComponent),
    title: 'Season Awards',
    canActivate: [isStaffGuard],
    data: COMMISSIONER_AREA
  },
  {
    path: 'seasonRulesEdit/:seasonID',
    loadComponent: () => import('./features/league/seasonRulesEdit/seasonRulesEdit.component').then(m => m.SeasonRulesEditComponent),
    title: 'Season Rules Edit',
    canActivate: [isStaffGuard],
    canDeactivate: [(editor: { canLeave(): boolean }) => editor.canLeave()],
    data: COMMISSIONER_AREA
  },
  {
    path: 'sysadmin',
    loadComponent: () => import('./features/admin/sysAdmin/sysAdmin.component').then(m => m.SysAdminComponent),
    title: 'SysAdmin',
    canActivate: [isSysAdminGuard],
    data: SYSADMIN_AREA
  },
  {
    path: 'sysadmin/historicalimport',
    loadComponent: () => import('./features/admin/sysAdmin/historicalImport/historicalImport.component').then(m => m.HistoricalImportComponent),
    title: 'Historical Import',
    canActivate: [isSysAdminGuard],
    data: SYSADMIN_AREA
  },
  {
    path: 'sysadmin/jobs',
    loadComponent: () => import('./features/admin/sysAdmin/jobs/jobs.component').then(m => m.JobsComponent),
    title: 'Jobs',
    canActivate: [isSysAdminGuard],
    data: SYSADMIN_AREA
  },
  {
    path: 'sysadmin/telemetry',
    loadComponent: () => import('./features/admin/sysAdmin/telemetry/telemetry.component').then(m => m.TelemetryComponent),
    title: 'Telemetry',
    canActivate: [isSysAdminGuard],
    data: SYSADMIN_AREA
  },
  {
    // Not under /sysadmin: this path is the registered sign-in redirect of the Infinite Client
    path: 'infiniteclient',
    loadComponent: () => import('./features/admin/sysAdmin/infiniteClient/infiniteClient.component').then(m => m.InfiniteClientComponent),
    title: 'Infinite Client',
    canActivate: [isSysAdminGuard],
    data: SYSADMIN_AREA
  },
  {
    path: 'sysadmin/databasebackup',
    loadComponent: () => import('./features/admin/sysAdmin/databaseBackup/databaseBackup.component').then(m => m.DatabaseBackupComponent),
    title: 'Database Backup',
    canActivate: [isSysAdminGuard],
    data: SYSADMIN_AREA
  },
  {
    path: 'usermanagement',
    loadComponent: () => import('./features/admin/userManagement/userManagement.component').then(m => m.UserManagementComponent),
    title: 'User Management',
    canActivate: [isSysAdminGuard],
    data: SYSADMIN_AREA
  },
  {
    path: 'usermanagement/createuser',
    loadComponent: () => import('./features/admin/userManagement/createUser/createUser.component').then(m => m.CreateUserComponent),
    title: 'Create User',
    canActivate: [isSysAdminGuard],
    data: SYSADMIN_AREA
  },
  {
    path: 'usermanagement/edituser/:userID',
    loadComponent: () => import('./features/admin/userManagement/editUser/editUser.component').then(m => m.EditUserComponent),
    title: 'Edit User',
    canActivate: [isSysAdminGuard],
    data: SYSADMIN_AREA
  },
  {
    path: 'usermanagement/mergeuser',
    loadComponent: () => import('./features/admin/userManagement/mergeUser/mergeUser.component').then(m => m.MergeUserComponent),
    title: 'Merge User',
    canActivate: [isSysAdminGuard],
    data: SYSADMIN_AREA
  },
  {
    path: 'usermanagement/mergeuser/:fromInput',
    loadComponent: () => import('./features/admin/userManagement/mergeUser/mergeUser.component').then(m => m.MergeUserComponent),
    title: 'Merge User',
    canActivate: [isSysAdminGuard],
    data: SYSADMIN_AREA
  },
  {
    path: 'usermanagement/mergeuser/:fromInput/:toInput',
    loadComponent: () => import('./features/admin/userManagement/mergeUser/mergeUser.component').then(m => m.MergeUserComponent),
    title: 'Merge User',
    canActivate: [isSysAdminGuard],
    data: SYSADMIN_AREA
  },
  {
    path: 'usermanagement/claims',
    loadComponent: () => import('./features/admin/userManagement/gamertagClaims/gamertagClaims.component').then(m => m.GamertagClaimsComponent),
    title: 'Gamertag Claims',
    canActivate: [isSysAdminGuard],
    data: SYSADMIN_AREA
  },
  {
    path: 'usermanagement/merges',
    loadComponent: () => import('./features/admin/userManagement/merges/merges.component').then(m => m.MergesComponent),
    title: 'Merges',
    canActivate: [isSysAdminGuard],
    data: SYSADMIN_AREA
  },
  {
    path: 'usermanagement/pastgamertags',
    loadComponent: () => import('./features/admin/userManagement/pastGamertags/pastGamertags.component').then(m => m.PastGamertagsComponent),
    title: 'Past Gamertags',
    canActivate: [isSysAdminGuard],
    data: SYSADMIN_AREA
  },
  {
    // An Xbox account's saved games, whether or not anyone has a site account for it
    path: 'xbox/:xuid',
    loadComponent: () => import('./features/players/xboxAccount/xboxAccount.component').then(m => m.XboxAccountComponent),
    title: 'Xbox Account'
  },
  {
    path: 'profile/:userID',
    loadComponent: () => import('./features/players/profile/profile.component').then(m => m.ProfileComponent),
    title: 'User Profile'
  },
  {
    // A team's franchise across seasons: every season's team of its name in its league
    path: 'history/team/:teamID',
    loadComponent: () => import('./features/league/teamHistory/teamHistory.component').then(m => m.TeamHistoryComponent),
    title: 'Team History'
  },
  {
    path: 'seasons',
    loadComponent: () => import('./features/league/seasons/seasons.component').then(m => m.SeasonsComponent),
    title: 'Seasons'
  },
  {
    path: 'leaderboards',
    loadComponent: () => import('./features/players/leaderboards/leaderboards.component').then(m => m.LeaderboardsComponent),
    title: 'Leaderboards'
  },
  {
    path: 'late-league',
    loadComponent: () => import('./features/lateLeague/lateLeague.component').then(m => m.LateLeagueComponent),
    title: 'Late League'
  },
  {
    path: 'late-league/:matchmakingSeasonID',
    loadComponent: () => import('./features/lateLeague/lateLeague.component').then(m => m.LateLeagueComponent),
    title: 'Late League'
  },
  {
    path: 'late-league/events/new',
    loadComponent: () => import('./features/lateLeague/lateLeagueEventForm/lateLeagueEventForm.component').then(m => m.LateLeagueEventFormComponent),
    title: 'New Late League event',
    canActivate: [isStaffGuard]
  },
  {
    path: 'late-league/events/:eventID',
    loadComponent: () => import('./features/lateLeague/lateLeagueEvent/lateLeagueEvent.component').then(m => m.LateLeagueEventComponent),
    title: 'Late League event'
  },
  {
    path: 'late-league/events/:eventID/edit',
    loadComponent: () => import('./features/lateLeague/lateLeagueEventForm/lateLeagueEventForm.component').then(m => m.LateLeagueEventFormComponent),
    title: 'Edit Late League event',
    canActivate: [isStaffGuard]
  },
  {
    path: 'blog',
    loadComponent: () => import('./features/blog/blogList/blogList.component').then(m => m.BlogListComponent),
    title: 'Blog'
  },
  {
    path: 'blog/new',
    loadComponent: () => import('./features/blog/blogEditor/blogEditor.component').then(m => m.BlogEditorComponent),
    title: 'New Post',
    canActivate: [isBlogWriterGuard],
    canDeactivate: [(editor: { canLeave(): boolean }) => editor.canLeave()]
  },
  {
    path: 'blog/:blogPostID',
    loadComponent: () => import('./features/blog/blogPost/blogPost.component').then(m => m.BlogPostComponent),
    title: 'Blog Post'
  },
  {
    path: 'blog/:blogPostID/edit',
    loadComponent: () => import('./features/blog/blogEditor/blogEditor.component').then(m => m.BlogEditorComponent),
    title: 'Edit Post',
    canActivate: [isBlogWriterGuard],
    canDeactivate: [(editor: { canLeave(): boolean }) => editor.canLeave()]
  },
  {
    path: 'chat',
    loadComponent: () => import('./features/chat/chat.component').then(m => m.ChatComponent),
    title: 'Chat'
  },
  {
    path: 'excel',
    loadComponent: () => import('./features/admin/excel/excel.component').then(m => m.ExcelComponent),
    title: 'Excel Exporter',
    canActivate: [isStaffGuard]
  },
  {
    path: 'excel/:inputSpreadsheetId/:inputSheetName',
    loadComponent: () => import('./features/admin/excel/excel.component').then(m => m.ExcelComponent),
    title: 'Excel Exporter',
    canActivate: [isStaffGuard]
  },
  {
    path: 'commissioner-dashboard',
    loadComponent: () => import('./features/league/commissionerDashboard/commissionerDashboard.component').then(m => m.CommissionerDashboardComponent),
    title: 'Commissioner Dashboard',
    canActivate: [isStaffGuard],
    data: COMMISSIONER_AREA
  },
  {
    path: 'stat-flags',
    loadComponent: () => import('./features/league/statFlags/statFlags.component').then(m => m.StatFlagsComponent),
    title: 'Stat Flags',
    // Commissioners or sysadmins, matching the API's role check and the match page's own marker
    canActivate: [isStaffGuard],
    data: COMMISSIONER_AREA
  },
  {
    path: 'trades',
    loadComponent: () => import('./features/league/trades/waitingTrades/waitingTrades.component').then(m => m.WaitingTradesComponent),
    title: 'Trades to decide',
    canActivate: [isStaffGuard],
    data: COMMISSIONER_AREA
  },
  {
    path: 'audit-log',
    loadComponent: () => import('./features/admin/auditLog/auditLog.component').then(m => m.AuditLogComponent),
    title: 'Audit Log',
    // Commissioners or sysadmins, matching the API's role check
    canActivate: [isStaffGuard],
    data: COMMISSIONER_AREA
  },
  {
    path: 'vod-review',
    loadComponent: () => import('./features/league/vodReview/vodReview.component').then(m => m.VodReviewComponent),
    title: 'VOD Review',
    canActivate: [isStaffGuard],
    data: COMMISSIONER_AREA
  },
  {
    path: 'court-models',
    loadComponent: () => import('./features/admin/courtModels/courtModels.component').then(m => m.CourtModelsComponent),
    title: 'Court Models',
    canActivate: [isSysAdminGuard],
    data: SYSADMIN_AREA
  },
  {
    path: 'reschedule-request/:seasonMatchID',
    loadComponent: () => import('./features/league/rescheduleRequest/rescheduleRequest.component').then(m => m.RescheduleRequestComponent),
    title: 'Request Reschedule',
    canActivate: [isSignedInGuard]
  },
  {
    path: '**',
    loadComponent: () => import('./core/layout/notFound/notFound.component').then(m => m.NotFoundComponent),
    title: 'Page Not Found'
  },
];
