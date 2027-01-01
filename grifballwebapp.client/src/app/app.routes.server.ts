import { RenderMode, ServerRoute } from '@angular/ssr';

/**
 * How each page is served. Rendered on the server, as whoever the visitor is: the session cookie
 * goes with the server's API calls (ServerApiBackend), so a signed-in user gets their own page
 * (their name, the commissioner tools, the admin pages) before the app's scripts have loaded. Such a
 * page is never cached (server.ts). Every page, drawn with the site's colors (the visitor's own are in their
 * browser, which draws the theme editor again with theirs: ThemeComponent skips hydration); drawn only in the
 * browser, it showed nothing until all of the app's scripts had run.
 */
export const serverRoutes: ServerRoute[] = [
  ...[
    '',
    'season/:seasonID',
    'season/:seasonID/signups',
    'season/:seasonID/signupForm',
    'season/:seasonID/vote',
    'season/:seasonID/teams',
    'season/:seasonID/trades',
    'season/:seasonID/draft',
    'season/:seasonID/team/:teamID',
    'season/:seasonID/leaderboards',
    'season/:seasonID/playergrades',
    'season/:seasonID/rules',
    'seasonmatch/:seasonMatchID',
    'match/:matchID',
    'profile/:userID',
    'xbox/:xuid',
    'history/team/:teamID',
    'seasons',
    'leaderboards',
    'late-league',
    'late-league/:matchmakingSeasonID',
    'late-league/events/new',
    'late-league/events/:eventID',
    'late-league/events/:eventID/edit',
    'chat',
    'blog',
    'blog/new',
    'blog/:blogPostID',
    'blog/:blogPostID/edit',
    'login',
    'verify',
    'register',
    'reset-password',
    'seasonManager',
    'seasonEdit/:seasonID',
    'seasonAvailability/:seasonID',
    'seasonAwardsEdit/:seasonID',
    'seasonRulesEdit/:seasonID',
    'sysadmin',
    'sysadmin/**', // historical import, jobs, telemetry, the Infinite Client, database backup
    'infiniteclient', // the Infinite Client's registered sign-in redirect
    'usermanagement',
    'usermanagement/**', // the user editor, merging and gamertag claims
    'excel',
    'excel/**',
    'commissioner-dashboard',
    'stat-flags',
    'trades',
    'audit-log',
    'court-models',
    'vod-review',
    'reschedule-request/:seasonMatchID',
  ].map((path): ServerRoute => ({ path, renderMode: RenderMode.Server })),
  // Anything else is the not-found page
  { path: '**', renderMode: RenderMode.Server, status: 404 },
];
