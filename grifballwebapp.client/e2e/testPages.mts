// The site's routes and its dialogs/menus/pickers, shared by e2e/a11y.spec.ts (axe on every page and
// every overlay) and e2e/design-rules.spec.ts (font size, padding, tap targets, clipping, overflow
// and overlap on every page and every overlay). Keeping the list and the "how do I open this
// overlay" steps in one place means both specs check the same pages in the same states.
import { expect, type Locator, type Page } from '@playwright/test';
import type { QueueStatusDto, SeasonListItemDto } from '../src/generated/api/models';
import { routeLiveHub } from './liveHubRoute.mts';
import { MOCK_NOW, mockResponse, outbidLive, signIn, typed, type Role } from './mockApi.mts';

export const SITE = `http://localhost:${process.env.E2E_PORT ?? 4300}`;

// The pages anyone can open. Signed in, also the user's own profile; a visitor also has the pages
// for signing in, which a signed-in user has no use for.
export const PUBLIC = [
  '/', '/season/12', '/season/12?tab=schedule', '/season/12?tab=bracket', '/season/12/signups',
  '/season/12/vote', '/season/13/draft', '/season/14/draft', '/season/16/draft', '/season/12/draft', '/season/12/teams', '/season/12/trades', '/season/12/team/1', '/season/12/playergrades', '/season/12/rules', '/season/13/rules', '/seasonmatch/31',
  '/match/0f8fad5b-d9cb-469f-a165-70867728950e',
  // A Waypoint match the site has no record of (a link to it from elsewhere): its "not found"
  '/match/00000000-0000-0000-0000-000000000000',
  '/no-such-page',
  // A season backfilled from the historical archive: its banner, champions, stats and what-is-missing notices
  '/season/5', '/season/5?tab=schedule', '/season/5?tab=bracket', '/season/5/teams', '/season/5/leaderboards', '/season/5/team/41',
  '/seasons', '/leaderboards',
  // A franchise across seasons (the team page's history link), and Late League: the queue and an archived season
  '/history/team/1', '/late-league', '/late-league/3', '/late-league/events/1',
];
export const VISITOR = ['/profile/117', '/login', '/login?method=password', '/register', '/register?method=password', '/reset-password?token=e2e-reset-token'];
// The commissioners' and admins' pages (a visitor is sent home from them)
export const SIGNED_IN = [
  // For someone signed in (a visitor is sent to Login and back): filling in a season's signup, asking to reschedule a match
  '/season/13/signupForm', '/reschedule-request/31',
  '/profile/999', '/seasonManager', '/seasonEdit/0', '/seasonEdit/12', '/seasonAvailability/12', '/season/15/draft', '/seasonRulesEdit/12', '/seasonRulesEdit/13', '/seasonAwardsEdit/12', '/commissioner-dashboard', '/audit-log', '/stat-flags', '/trades', '/court-models', '/vod-review',
  '/excel', '/excel/1xGrifballAutumnBrawl2026/Week%203', '/sysadmin', '/infiniteclient', '/usermanagement', '/usermanagement/createuser',
  '/usermanagement/edituser/2', '/usermanagement/mergeuser', '/usermanagement/mergeuser/2', '/usermanagement/mergeuser/2/3',
  '/usermanagement/claims', '/usermanagement/merges', '/usermanagement/pastgamertags', '/usermanagement/pastgamertags?xboxUserID=2535400000000117',
  '/sysadmin/historicalimport', '/sysadmin/jobs', '/sysadmin/databasebackup',
  // Staff make and change Late League events
  '/late-league/events/new', '/late-league/events/2/edit',
  // The Telemetry page on its Overview (metrics), and opened on a trace from a link (its waterfall)
  '/sysadmin/telemetry', '/sysadmin/telemetry?trace=4bf92f3577b34da6a3ce929d0e0e4736',
];

/** Every route, by role: a visitor's pages, and a signed-in commissioner/admin's. */
export const ROUTES: { role: Role, label: string, paths: string[] }[] = [
  { role: 'anon', label: 'signed out', paths: [...PUBLIC, ...VISITOR] },
  { role: 'admin', label: 'signed in', paths: [...PUBLIC, ...SIGNED_IN] },
];

/** Logs in as `role` (nothing for a visitor), freezes the clock and mocks the backend. */
export async function mockBackend(page: Page, role: Role): Promise<void> {
  await signIn(page.context(), role);
  await page.clock.setFixedTime(new Date(MOCK_NOW));
  // Hermetic: the app and its fonts are all served locally.
  await page.route(url => url.hostname !== 'localhost', route => route.abort());
  await page.route('**/hub/**', route => route.fulfill({ status: 404, body: '' }));
  await page.route('**/api/**', route => {
    const url = new URL(route.request().url());
    const mocked = mockResponse(role, url.pathname, url.search);
    return mocked ? route.fulfill(mocked) : route.fulfill({ status: 404, body: '' });
  });
}

/** Opens a page and waits for it to settle (settled): its data loaded, the web fonts in, rows faded in, the header still. */
export async function open(page: Page, path: string): Promise<void> {
  await page.goto(SITE + path, { waitUntil: 'networkidle' });
  await settled(page);
}

/**
 * Answers the awards editor's voting with <changes> over an open vote, and opens the editor again in the app (left and gone back to: a reload
 * would be rendered on the server, with its own answers).
 */
async function answerVoting(page: Page, changes: Record<string, unknown>): Promise<void> {
  await page.route('**/api/seasons/12/awards/voting', route => route.fulfill({ json: {
    stage: 'Open', openedAt: '2026-12-20T00:00:00Z', closesAt: '2026-12-31T20:00:00Z', closedAt: null, isCounted: false, isSeasonOver: true,
    seasonEndsAt: '2026-12-15T00:00:00Z', isReopened: false, announcedWinners: [], leftOff: [], awards: [{ name: 'MVP', candidates: 'Player' }], ...changes,
  } }));
  await page.locator('a.hud-kicker').click();
  await expect(page).toHaveURL(/\/seasonEdit\/12$/);
  await page.goBack({ waitUntil: 'networkidle' });
  await settled(page);
}

/** Opens the match page's replay on the whole screen, at the only goal of its film, and gives what fills it. */
async function openReplay(page: Page): Promise<Locator> {
  await page.getByRole('heading', { name: 'Replay', exact: true }).scrollIntoViewIfNeeded();
  // By the film's own slider, a little before the goal at 30 seconds: the button for it says so for a moment, which would be waited for at every size
  await page.getByLabel('Position in the match').fill('28');
  await page.getByRole('button', { name: 'Full screen', exact: true }).click();
  const player = page.locator('.rp--full');
  await expect(player.getByRole('button', { name: 'Leave full screen' })).toBeVisible();
  await expect(player.getByRole('status')).toBeEmpty();
  return player;
}

/** Back to the page, its player's buttons there again. */
async function leaveReplay(page: Page): Promise<void> {
  const [leave, close] = ['Leave full screen', 'Close'].map(name => page.locator('.rp--full').getByRole('button', { name, exact: true }));
  if (await close.isVisible()) await close.click();
  await leave.click();
  await expect(page.locator('.rp--full')).toHaveCount(0);
}

/**
 * A state of a page that a click (or typing) reaches without a new route: a dialog, menu or picker open, or in the page
 * itself a tab, a filter, a panel, an empty or error state. Each is checked by axe (a11y.spec.ts) and the design rules
 * (design-rules.spec.ts), and screenshotted at every size and checked to fit (layout.spec.ts). A new tab is one entry.
 *
 * `role` and `path` are what to mock and open first, `setup` reaches the state (clicking, hovering, typing, ...) and
 * returns the locator now shown, or null if it does not apply at the current viewport (the nav drawer's button only
 * shows on narrow screens). `close`: undefined closes with Escape (and checks the overlay is gone); a function replaces
 * that with its own close-and-check; null (a tooltip, or a state of the page itself) does neither, since the next
 * navigation clears it.
 *
 * `sheet`: the contact sheet its screenshots go on (screenshots/<sheet>/<name>/, e2e/contact-sheets.mjs), the page's
 * it opens on, so a page's tabs and dialogs are reviewed together. `parts`: for a state in the page (a tab, a panel),
 * its main parts, checked like a page's are (on screen, not on top of one another, the header's parts too); without
 * them it is an overlay above the page, and only it is checked to fit the screen.
 */
export interface Overlay {
  name: string;
  role: Role;
  path: string;
  sheet: string;
  parts?: string[];
  setup(page: Page): Promise<Locator | null>;
  close?: ((page: Page) => Promise<void>) | null;
}

/** The page's heading, the part every state in a page has (`Overlay.parts`). */
export const HEADING = 'text:main h1';
/** The page's tab buttons or links (`Overlay.parts`). */
export const TABS = '.hud-tab';

/**
 * Picks the tab named `name` in a row of tab buttons (`.hud-tabs`: a role="group", or a <nav>) and waits for it to be
 * the one pressed.
 */
export async function pickTab(tabs: Locator, name: string): Promise<void> {
  const tab = tabs.getByRole('button', { name, exact: true });
  await tab.click();
  await expect(tab).toHaveAttribute('aria-pressed', 'true');
}

/** Opens the list of choices labeled `label` and gives it, shown. */
export async function openList(page: Page, label: string): Promise<Locator> {
  await page.getByRole('combobox', { name: label, exact: true }).click();
  const list = page.getByRole('listbox');
  await expect(list).toBeVisible();
  return list;
}

/** A state's screenshots' folder name: its name, lower case, words joined by dashes. */
export function slug(name: string): string {
  return name.toLowerCase().replace(/[^a-z0-9]+/g, '-').replace(/^-|-$/g, '');
}

/**
 * Opens the quick search from the header's Search button, its input focused. `query`: typed, then waited on until
 * the list (or, for a failing search, the Try again button) shows.
 */
export async function openQuickSearch(page: Page, query?: string): Promise<Locator> {
  await page.locator('header').getByRole('button', { name: 'Search', exact: true }).click();
  const dialog = page.getByRole('dialog', { name: 'Quick search' });
  const input = dialog.getByRole('combobox');
  await expect(input).toBeFocused();
  if (query !== undefined) {
    await input.fill(query);
    await expect(dialog.locator('.qs-status')).not.toContainText('Searching');
    await expect(dialog.locator('.qs-item, .qs-retry, .qs-status:has-text("Nothing matches")').first()).toBeVisible();
  }
  return dialog;
}

/** The quick search's answer replaced, for the states the mock API does not give (none found, a failure). */
async function answerQuickSearch(page: Page, answer: { status: number, body: string }): Promise<void> {
  await page.route('**/api/search**', route => route.fulfill({ ...answer, contentType: 'application/json' }));
}

/**
 * Types `query` in the leaderboards' player search and waits for its suggestions (the mock answers the same players to
 * anything: the two Old Timers, current gamertag and archive, and two more).
 */
export async function openPlayerSearch(page: Page, query = 'old'): Promise<Locator> {
  await page.getByRole('combobox', { name: 'Find player standing' }).fill(query);
  const list = page.getByRole('listbox', { name: 'Players found' });
  await expect(list.getByRole('option')).toHaveCount(4);
  return list;
}

/** Picks one of the leaderboards' table boards: its table is the one shown, headed by `column`. */
async function showBoard(page: Page, board: string, column: string): Promise<Locator> {
  await pickTab(page.getByRole('group', { name: 'Leaderboard' }), board);
  const table = page.locator('app-leaderboards .hud-table-wrap');
  await expect(table.locator('thead')).toContainText(column);
  return table;
}

/** The match page's box score on one game (its tab), as a commissioner sees it: the game's Edit and Unreport. */
async function showGame(page: Page, game: number): Promise<void> {
  await page.getByRole('button', { name: `Game ${game}`, exact: true }).click();
  await expect(page.getByRole('button', { name: `Unreport game ${game}` })).toBeVisible();
}

/** Opens the match page's "Enter a game by hand" form. */
export async function openManualGameForm(page: Page): Promise<Locator> {
  await page.getByRole('button', { name: 'Enter a game by hand' }).click();
  const form = page.getByRole('form', { name: 'Manual game entry' });
  await expect(form.getByRole('checkbox').first()).toBeVisible();
  return form;
}

/** Asks to unreport game 2 (entered by hand) from the box score: its confirmation. */
export async function openUnreportConfirmation(page: Page): Promise<Locator> {
  await showGame(page, 2);
  await page.getByRole('button', { name: 'Unreport game 2' }).click();
  const confirm = page.getByRole('group', { name: 'Confirm unreporting game 2' });
  await expect(confirm).toContainText('entered by hand');
  return confirm;
}

/** Reports a possible match from Waypoint to the series (which has games): the choice of new game or replacement. */
export async function openReplaceChoice(page: Page): Promise<Locator> {
  await page.locator('.lobby-possible').getByRole('button', { name: 'SUBMIT' }).click();
  const choice = page.getByRole('group', { name: 'Is this a new game, or does it replace one?' });
  await expect(choice.getByRole('button', { name: 'Replaces game 2 (entered by hand)' })).toBeVisible();
  return choice;
}

/** Closes one of the match page's panels (not dialogs: Esc does nothing there) with its own Cancel. */
export async function cancelPanel(page: Page, panel: Locator): Promise<void> {
  await panel.getByRole('button', { name: 'Cancel' }).click();
  await expect(panel).toHaveCount(0);
}

/** The queue panel, its status answered with `changes` (the mock's: open, joinable signed in), the page loaded again. */
async function queueAs(page: Page, changes: Partial<QueueStatusDto>): Promise<Locator> {
  await page.route('**/api/queue', route => route.fulfill({ status: 200, contentType: 'application/json',
    body: JSON.stringify(typed('getQueueStatus', { ...QUEUE_STATUS, ...changes })) }));
  await open(page, page.url().slice(SITE.length));
  return page.locator('app-late-league-queue');
}

/** The queue as a signed-in player with a gamertag sees it (mockApi.mts's /api/queue). */
const QUEUE_STATUS: QueueStatusDto = { count: 6, open: true, signedIn: true, hasGamertag: true, inQueue: false, inMatch: false, lowPriorityGames: 0, banned: false, banEndsAt: null, banReason: null };
/** The queue panel's count of players, shown in every state but a failed load. */
const QUEUE_COUNT = '.late-league-queue__count';

/** Opens the navigation drawer from the header's menu button, which only shows where the links do not all fit. */
async function openDrawer(page: Page): Promise<Locator | null> {
  const menuButton = page.locator('.hud-header__menu');
  if (!(await menuButton.isVisible()))
    return null;
  await menuButton.click();
  const drawer = page.locator('mat-sidenav');
  await expect(page.locator('mat-sidenav a').first()).toBeInViewport();
  // Slid all the way in
  await expect(drawer).toHaveCSS('transform', 'none');
  return drawer;
}

async function closeDrawer(page: Page): Promise<void> {
  await page.getByRole('button', { name: 'Close menu' }).click();
  await expect(page.locator('mat-sidenav')).toBeHidden();
}

/** Closes the quick search with Esc: it is gone, and the focus is back on the header's Search button. */
async function closeQuickSearch(page: Page): Promise<void> {
  await page.keyboard.press('Escape');
  await expect(page.getByRole('dialog', { name: 'Quick search' })).toHaveCount(0);
  await expect(page.locator('header').getByRole('button', { name: 'Search', exact: true })).toBeFocused();
}

/** Opens one of the Telemetry page's tabs (the page is on Overview). */
async function telemetryTab(page: Page, tab: 'Logs' | 'Traces'): Promise<void> {
  await pickTab(page.getByRole('group', { name: 'Telemetry' }), tab);
}

/** Opens the Telemetry page's Logs tab and the first (the error's) log line. */
async function openLogLine(page: Page): Promise<Locator> {
  await telemetryTab(page, 'Logs');
  await page.locator('.tm-log-line').first().click();
  const detail = page.locator('.tm-detail');
  await expect(detail).toContainText('MatchPullService');
  return detail;
}

/** Shows the claims of one status (the gamertag claims page's tabs); `text`: in the claims then shown. */
async function showClaims(page: Page, status: 'Approved' | 'Rejected', text: string): Promise<Locator> {
  await pickTab(page.getByRole('group', { name: 'Claim status' }), status);
  const table = page.getByRole('region', { name: 'Gamertag claims', exact: true });
  await expect(table).toContainText(text);
  return table;
}

/** The archive season 5's player stats: a phase picked, or a filter typed. */
const SEASON_STATS = 'app-season-player-stats';

/** Types in a page's search box and waits for what it shows then (`shown`). */
async function search(box: Locator, query: string, shown: Locator): Promise<Locator> {
  await box.fill(query);
  await expect(shown.first()).toBeVisible();
  return shown.first();
}

export const OVERLAYS: Overlay[] = [
  {
    // A bid draft in progress, staff bidding for a team: the question before the bid goes, with what is left afterwards
    name: 'draft board, the question before a bid', role: 'admin', path: '/season/14/draft', sheet: 'draft-board',
    parts: [HEADING, 'app-bid-draft .question'],
    setup: async page => {
      await page.getByLabel('Bid for').click();
      await page.getByRole('option', { name: 'Gravity Wells' }).click();
      await page.getByLabel('Your bid on Warthog Wes').fill('120');
      await page.getByRole('button', { name: 'Bid on Warthog Wes' }).click();
      const question = page.locator('app-bid-draft .question');
      await expect(question).toContainText('Bid 120 on Warthog Wes? 480 left afterwards.');
      await expect(question.getByRole('button', { name: 'Confirm bid on Warthog Wes' })).toBeFocused();
      return question;
    },
    close: null,
  },
  {
    // A captain's team loses the lead while they look at the board: the live hub pushes it
    name: 'draft board, outbid', role: 'player', path: '/season/14/draft', sheet: 'draft-board',
    parts: [HEADING, 'app-bid-draft .outbid'],
    setup: async page => {
      // No one else on the site: the footer is not what this is about
      const hub = await routeLiveHub(page, { online: 0, members: 0, guests: 0, pages: [] });
      await page.reload();
      await expect(page.locator('app-bid-draft .player').first()).toBeVisible();
      await expect.poll(() => hub.open()).toBeGreaterThan(0);
      await expect.poll(() => hub.watched()).toContain('draft:14');
      hub.snapshot('draft:14', outbidLive);
      const notice = page.locator('app-bid-draft .outbid');
      await expect(notice).toContainText('Outbid on Needler Nan: 70 by Gravity Wells');
      await expect(notice).toContainText('4:58 left');
      return notice;
    },
    close: null,
  },
  {
    // Before the captains are locked: the numbers that don't fit, and that locking is still allowed
    name: 'draft board, check before locking', role: 'admin', path: '/season/15/draft', sheet: 'draft-board',
    parts: [HEADING, 'app-bid-setup .notice'],
    setup: async page => {
      const warning = page.locator('app-bid-setup .notice');
      await expect(warning).toContainText('3 players for 4 places.');
      return warning;
    },
    close: null,
  },
  {
    // The season editor's draft section, a bid draft's rules in it
    name: 'season editor, bid draft', role: 'admin', path: '/seasonEdit/12', sheet: 'season-editor',
    parts: [HEADING, 'app-draft-settings mat-form-field'],
    setup: async page => {
      const draft = page.locator('app-draft-settings section');
      await expect(draft.getByLabel('Money')).toHaveValue('600');
      await draft.evaluate(section => section.scrollIntoView({ block: 'center' }));
      return draft;
    },
    close: null,
  },
  {
    // The bidding is over: the captain on deck is asked before their pick is made
    name: 'draft board, picking a player left', role: 'player', path: '/season/16/draft', sheet: 'draft-board',
    parts: [HEADING, 'app-bid-draft .question'],
    setup: async page => {
      await page.getByRole('button', { name: 'Pick Spartan Sam' }).click();
      const question = page.locator('app-bid-draft .question');
      await expect(question).toContainText("Pick Spartan Sam for MasterChief117's Crew?");
      return question;
    },
    close: null,
  },
  {
    // The empty values filled in with half of the league's last bid prices, before they are saved
    name: 'draft board, values filled in', role: 'admin', path: '/season/15/draft', sheet: 'draft-board',
    parts: [HEADING, 'app-bid-setup .box'],
    setup: async page => {
      await page.getByRole('button', { name: /^Fill Empty Values from/ }).click();
      const setup = page.locator('app-bid-setup');
      await expect(setup).toContainText('2 filled in with half of what was paid');
      await expect(page.getByLabel('Value of Spartan Sam')).toHaveValue('100');
      return setup;
    },
    close: null,
  },
  {
    // A bid draft paused: the bids still open, below the teams
    name: 'draft board, open bids', role: 'admin', path: '/season/15/draft', sheet: 'draft-board',
    parts: [HEADING, 'app-bid-draft .player'],
    setup: async page => {
      const bids = page.locator('app-bid-draft .players').first();
      await expect(bids.getByText('Paused')).toHaveCount(2);
      return bids;
    },
    close: null,
  },
  // The header's: the user's menu, the navigation drawer and the quick search
  {
    name: 'user menu', role: 'admin', path: '/', sheet: 'home',
    setup: async page => {
      await page.locator('button.hud-user').click();
      const menu = page.getByRole('menu');
      await expect(page.getByRole('menuitem').first()).toBeFocused();
      return menu;
    },
  },
  {
    // The menu button is there when the links do not all fit in the header (on phones); at wider sizes there is
    // nothing to open.
    name: 'navigation drawer', role: 'admin', path: '/', sheet: 'home',
    setup: openDrawer,
    close: closeDrawer,
  },
  {
    name: 'navigation drawer, signed out', role: 'anon', path: '/', sheet: 'home-signed-out',
    setup: openDrawer,
    close: closeDrawer,
  },
  {
    // Flipyap's chat, opened from the pet in the corner: solid, so the page behind never shows through its words
    name: "Flipyap's chat", role: 'anon', path: '/', sheet: 'home-signed-out',
    setup: async page => {
      await page.getByRole('button', { name: 'Chat with Flipyap' }).click();
      const chat = page.getByRole('region', { name: 'Chat with Flipyap' });
      await expect(chat).toBeVisible();
      const panel = chat.locator('.flipyap-chat');
      await expect(panel).toHaveCSS('background-color', /^rgb\(\d+, \d+, \d+\)$/);
      return chat;
    },
    close: async page => {
      await page.keyboard.press('Escape');
      await expect(page.getByRole('region', { name: 'Chat with Flipyap' })).toBeHidden();
    },
  },
  // The quick search (the header's Search button, or Ctrl+K): before anything is typed, signed out and in
  {
    name: 'quick search', role: 'anon', path: '/', sheet: 'home-signed-out',
    setup: page => openQuickSearch(page),
    close: closeQuickSearch,
  },
  {
    name: 'quick search, signed in', role: 'admin', path: '/season/12', sheet: 'season',
    setup: page => openQuickSearch(page),
    close: closeQuickSearch,
  },
  {
    // Players (two of one name, one found by a past gamertag, one by their Discord name), teams and seasons
    name: 'quick search, results', role: 'anon', path: '/', sheet: 'home-signed-out',
    setup: page => openQuickSearch(page, 'old'),
    close: closeQuickSearch,
  },
  {
    name: 'quick search, nothing found', role: 'anon', path: '/', sheet: 'home-signed-out',
    setup: async page => {
      await answerQuickSearch(page, { status: 200, body: JSON.stringify(typed('quickSearch', { players: [], teams: [], seasons: [] })) });
      return openQuickSearch(page, 'zzzz');
    },
    close: closeQuickSearch,
  },
  {
    name: 'quick search, failed', role: 'anon', path: '/', sheet: 'home-signed-out',
    setup: async page => {
      await answerQuickSearch(page, { status: 500, body: '' });
      const dialog = await openQuickSearch(page, 'old');
      await expect(dialog.getByRole('button', { name: 'Try again' })).toBeVisible();
      return dialog;
    },
    close: closeQuickSearch,
  },
  // The leaderboards: Leaderboard Cards is the page as it opens, plus each full table board, one format's goals,
  // the player search's suggestions, the player spotlight, and a search that finds nobody
  ...([['Championships', 'Titles'], ['Dynasties', 'Team'], ['Goals', 'Goals'], ['Kills', 'Kills'], ['Games played', 'Games played'], ['Carrier stops', 'Carrier stops']] as const)
    .map(([board, column]): Overlay => ({
      name: `leaderboards, ${board}`, role: 'anon', path: '/leaderboards', sheet: 'leaderboards',
      parts: [HEADING, TABS, 'app-leaderboards .hud-table-wrap'],
      setup: page => showBoard(page, board, column),
      close: null,
    })),
  {
    name: 'leaderboards, tournament goals', role: 'anon', path: '/leaderboards', sheet: 'leaderboards',
    parts: [HEADING, TABS, 'app-leaderboards .hud-table-wrap'],
    setup: async page => {
      const table = await showBoard(page, 'Goals', 'Goals');
      // Every format is chosen to start: leave Tournament alone
      await page.getByRole('combobox', { name: 'Format' }).click();
      await page.getByRole('option', { name: 'League season' }).click();
      await page.getByRole('option', { name: 'Late League' }).click();
      await page.keyboard.press('Escape');
      await expect(page.getByRole('option')).toHaveCount(0);
      await expect(table).toContainText('Banshee Bri');
      return table;
    },
    close: null,
  },
  {
    name: 'leaderboards, player suggestions', role: 'anon', path: '/leaderboards', sheet: 'leaderboards',
    setup: page => openPlayerSearch(page),
    close: async page => {
      await page.keyboard.press('Escape');
      await expect(page.getByRole('listbox', { name: 'Players found' })).toBeHidden();
    },
  },
  {
    // Not a dialog: the standing shown above the boards
    name: 'leaderboards, player spotlight', role: 'admin', path: '/leaderboards', sheet: 'leaderboards',
    parts: [HEADING, TABS, 'app-player-spotlight'],
    setup: async page => {
      const list = await openPlayerSearch(page, 'legend');
      await list.getByRole('option', { name: /Legendary/ }).click();
      const spotlight = page.locator('app-player-spotlight');
      await expect(spotlight).toContainText('Legendary');
      return spotlight;
    },
    close: null,
  },
  {
    name: 'leaderboards, no player found', role: 'anon', path: '/leaderboards', sheet: 'leaderboards',
    parts: [HEADING, TABS],
    setup: async page => {
      await page.route('**/api/leaderboards/player-rank**', route => route.fulfill({ status: 204, body: '' }));
      await page.getByRole('combobox', { name: 'Find player standing' }).fill('nobody at all');
      // The suggestions (the mock's players, whatever is typed) closed: the notice is not under them
      await page.keyboard.press('Escape');
      await page.locator('app-player-search').getByRole('button', { name: 'Search', exact: true }).click();
      const notice = page.locator('app-leaderboards .hud-empty');
      await expect(notice).toContainText('No player found matching "nobody at all"');
      return notice;
    },
    close: null,
  },
  // The seasons list: searched, filtered to one game, and nothing matching
  {
    name: 'seasons, searched', role: 'player', path: '/seasons', sheet: 'seasons',
    parts: [HEADING, '.season-card'],
    setup: page => search(page.locator('.seasons-filter--search input'), 'summer', page.locator('.season-card').filter({ hasText: 'Summer Smash' })),
    close: null,
  },
  {
    name: 'seasons, one game', role: 'player', path: '/seasons', sheet: 'seasons',
    parts: [HEADING, '.season-card'],
    setup: async page => {
      // The server filters the list (?gameVersionID=): the mock's seasons of that game
      await page.route('**/api/seasons**', route => {
        const { results } = JSON.parse(mockResponse('player', '/api/seasons')!.body) as { results: SeasonListItemDto[] };
        const halo3 = results.filter(s => s.gameVersionID === 1);
        return route.fulfill({ status: 200, contentType: 'application/json', body: JSON.stringify(typed('getSeasonList', { totalCount: halo3.length, results: halo3 })) });
      });
      await (await openList(page, 'Game')).getByRole('option', { name: 'Halo 3' }).click();
      const cards = page.locator('.season-card');
      await expect(cards).toHaveCount(1);
      return cards.first();
    },
    close: null,
  },
  {
    name: 'seasons, nothing matches', role: 'player', path: '/seasons', sheet: 'seasons',
    parts: [HEADING],
    setup: page => search(page.locator('.seasons-filter--search input'), 'zzzz', page.getByText('No seasons match.')),
    close: null,
  },
  // The season awards (#885), below the fold of their pages: the banner while the players vote, the drafts staff see, a winner's profile
  {
    name: 'awards voting, the banner', role: 'player', path: '/season/12', sheet: 'season',
    setup: async page => {
      const banner = page.locator('.season-voting');
      await expect(banner).toBeVisible();
      await banner.scrollIntoViewIfNeeded();
      return banner;
    },
    close: null,
  },
  {
    name: 'awards staff prepared, drafts', role: 'admin', path: '/season/12', sheet: 'season',
    setup: async page => {
      const drafts = page.locator('app-season-draft-awards .awards');
      await expect(drafts).toBeVisible();
      await drafts.scrollIntoViewIfNeeded();
      return drafts;
    },
    close: null,
  },
  {
    name: 'awards on a profile', role: 'player', path: '/profile/117', sheet: 'profile',
    setup: async page => {
      const awards = page.locator('section[aria-labelledby=awards-heading]');
      await expect(awards).toBeVisible();
      await awards.scrollIntoViewIfNeeded();
      return awards;
    },
    close: null,
  },
  // The awards editor's other states: before the season is over, and a closed vote with a new result waiting beside the announced one
  {
    name: 'awards editor, season not over', role: 'admin', path: '/seasonAwardsEdit/12', sheet: 'seasonAwardsEdit',
    setup: async page => {
      await answerVoting(page, { stage: 'NotOpened', openedAt: null, closesAt: null, closedAt: null, isSeasonOver: false, seasonEndsAt: '2027-03-01T00:00:00Z' });
      const voting = page.locator('section[aria-labelledby=awards-voting]');
      await expect(voting).toContainText('unlock when the season is over');
      return voting;
    },
    close: null,
  },
  {
    name: 'awards editor, closed vote', role: 'admin', path: '/seasonAwardsEdit/12', sheet: 'seasonAwardsEdit',
    setup: async page => {
      const winner = (userID: number, name: string) => ({ userID, teamID: 1, name, teamName: 'Red Rampage', value: null });
      await page.route('**/api/seasons/12/awards/staff', route => route.fulfill({ json: [
        { name: 'MVP', isPublished: true, givenByStaff: true, winners: [winner(7, 'Plasma Pete')] },
        { name: 'MVP', isPublished: false, givenByStaff: true, winners: [winner(8, 'Banshee Bri')] },
      ] }));
      await answerVoting(page, { stage: 'Closed', closedAt: '2026-12-31T20:00:00Z', isCounted: true, announcedWinners: ['MVP'] });
      const given = page.locator('section[aria-labelledby=awards-given]');
      await expect(given).toContainText('replaces the announced one');
      return page.locator('section[aria-labelledby=awards-voting]');
    },
    close: null,
  },
  // A season's player stats (the archive's season 5, on Overview): a phase, sorted by goals, and none matching
  {
    name: 'season stats, playoffs', role: 'player', path: '/season/5', sheet: 'season-archive',
    parts: [HEADING, TABS, `${SEASON_STATS} .hud-table-wrap`],
    setup: async page => {
      await pickTab(page.getByRole('group', { name: 'Phase' }), 'Playoffs');
      const table = page.locator(`${SEASON_STATS} .hud-table-wrap`);
      await expect(table.locator('tbody tr')).toHaveCount(1);
      return table;
    },
    close: null,
  },
  {
    name: 'season stats, regular season by goals', role: 'player', path: '/season/5', sheet: 'season-archive',
    parts: [HEADING, TABS, `${SEASON_STATS} .hud-table-wrap`],
    setup: async page => {
      await pickTab(page.getByRole('group', { name: 'Phase' }), 'Regular season');
      await page.locator(SEASON_STATS).getByRole('button', { name: 'Goals', exact: true }).click();
      const table = page.locator(`${SEASON_STATS} .hud-table-wrap`);
      await expect(table.getByRole('columnheader', { name: 'Goals', exact: true })).not.toHaveAttribute('aria-sort', 'none');
      return table;
    },
    close: null,
  },
  {
    name: 'season stats, columns preset', role: 'player', path: '/season/5', sheet: 'season-archive',
    parts: [HEADING, TABS, `${SEASON_STATS} .hud-table-wrap`],
    setup: async page => {
      await page.locator(SEASON_STATS).getByRole('combobox', { name: 'Columns' }).click();
      await page.getByRole('option', { name: 'Scoring & Ball' }).click();
      const table = page.locator(`${SEASON_STATS} .hud-table-wrap`);
      await expect(table.getByRole('columnheader', { name: 'Goals/G', exact: true })).toBeVisible();
      await expect(table.getByRole('columnheader', { name: 'W-L', exact: true })).toHaveCount(0);
      return table;
    },
    close: null,
  },
  {
    name: 'season leaderboards, regular season', role: 'player', path: '/season/5/leaderboards', sheet: 'season-archive',
    parts: [HEADING, TABS, 'app-season-leaderboards .lb-grid'],
    setup: async page => {
      await pickTab(page.getByRole('group', { name: 'Phase' }), 'Regular season');
      const grid = page.locator('app-season-leaderboards .lb-grid');
      await expect(grid).toContainText('Legendary');
      return grid;
    },
    close: null,
  },
  {
    name: 'season leaderboards, full table jump', role: 'player', path: '/season/5/leaderboards', sheet: 'season-archive',
    parts: [HEADING, TABS, `${SEASON_STATS} .hud-table-wrap`],
    setup: async page => {
      await page.locator('section[aria-labelledby="lb-card-goals"] .lb-card__more').click();
      await expect(page).toHaveURL(/\/season\/5\?rankBy=goals#season-players$/);
      const table = page.locator(`${SEASON_STATS} .hud-table-wrap`);
      await expect(table.getByRole('columnheader', { name: '#' })).toBeVisible();
      return table;
    },
    close: null,
  },
  {
    name: 'leaderboards, cards search', role: 'player', path: '/leaderboards', sheet: 'leaderboards',
    parts: [HEADING, 'app-leaderboards .hud-lb-grid'],
    setup: page => search(page.getByRole('searchbox', { name: 'Filter players by gamertag' }), 'zzzz', page.locator('app-leaderboards .hud-lb-empty').first()),
    close: null,
  },
  {
    name: 'season stats, no player matches', role: 'player', path: '/season/5', sheet: 'season-archive',
    parts: [HEADING, TABS],
    setup: page => search(page.getByRole('searchbox', { name: 'Filter players by gamertag or team' }), 'zzzz', page.getByText('No players match.')),
    close: null,
  },
  // Where an archived season came from
  {
    name: 'season source', role: 'anon', path: '/season/5', sheet: 'season-archive',
    setup: async page => {
      await page.getByRole('button', { name: 'View sources' }).click();
      const dialog = page.getByRole('dialog', { name: 'Where this came from' });
      await expect(dialog.locator('.src-item')).toHaveCount(2);
      // A whole entry can be read at every size, a phone on its side too
      const first = dialog.locator('.src-item').first();
      await first.scrollIntoViewIfNeeded();
      await expect(first).toBeInViewport({ ratio: 0.9 });
      // One way out is on screen: the × on a short screen, else the button at the end
      await expect(dialog.getByRole('button', { name: 'Close' })).toBeInViewport();
      await dialog.getByRole('heading', { name: 'Where this came from' }).scrollIntoViewIfNeeded();
      return dialog;
    },
    close: page => page.getByRole('dialog').getByRole('button', { name: 'Close' }).click(),
  },
  // A season's teams, searched: some found, and none
  {
    name: 'season teams, searched', role: 'player', path: '/season/12/teams', sheet: 'season-teams',
    parts: [HEADING, '.teams-toolbar', '.team-card'],
    setup: async page => {
      const card = await search(page.getByRole('searchbox', { name: 'Search teams or players' }), 'red', page.locator('.team-card'));
      await expect(page.locator('.teams-toolbar')).toContainText('Showing 1 of 6 teams');
      return card;
    },
    close: null,
  },
  {
    name: 'season teams, nothing found', role: 'player', path: '/season/12/teams', sheet: 'season-teams',
    parts: [HEADING, '.teams-toolbar'],
    setup: page => search(page.getByRole('searchbox', { name: 'Search teams or players' }), 'zzzz',
      page.locator('main').getByRole('button', { name: 'Clear search', exact: true }).last()),
    close: null,
  },
  // A profile: the service record's League and Late League totals, each game's era, and (on one's own) claiming a
  // past gamertag
  ...(['League', 'Late League'] as const).map((scope): Overlay => ({
    name: `profile, ${scope} record`, role: 'player', path: '/profile/117', sheet: 'profile',
    parts: [HEADING, 'app-service-record'],
    setup: async page => {
      await pickTab(page.getByRole('group', { name: 'Service record games' }), scope);
      return page.locator('app-service-record');
    },
    close: null,
  })),
  ...(['Halo 3', 'Halo Infinite'] as const).map((era): Overlay => ({
    name: `profile, ${era} era`, role: 'anon', path: '/profile/117', sheet: 'profile',
    parts: [HEADING, '.stat-card-grid'],
    setup: async page => {
      await pickTab(page.getByRole('navigation', { name: 'Game era filter' }), era);
      const cards = page.locator('.stat-card-grid');
      await expect(cards).toContainText(era === 'Halo 3' ? '8 - 2' : '27 - 15');
      return cards;
    },
    close: null,
  })),
  {
    name: 'profile, claiming a past gamertag', role: 'player', path: '/profile/117', sheet: 'profile',
    parts: [HEADING, '.pi-preview'],
    setup: async page => {
      await page.getByLabel('Old gamertag').fill('Old Timer');
      await page.getByRole('button', { name: 'Find its records' }).click();
      const preview = page.locator('.pi-preview');
      await expect(preview).toContainText('Summer League 2010');
      return preview;
    },
    close: null,
  },
  // The match page's box score on each game (it opens on the series totals), as anyone sees it
  ...([['Game 1', 'Waypoint ID'], ['Game 2', 'Entered by hand']] as const).map(([game, meta]): Overlay => ({
    name: `match, ${game}`, role: 'player', path: '/seasonmatch/31', sheet: 'match',
    parts: [HEADING, TABS, '.lobby-scoreboard'],
    setup: async page => {
      await pickTab(page.getByRole('group', { name: 'Scoreboard selection' }), game);
      const board = page.locator('.lobby-scoreboard');
      await expect(board.locator('.lobby-game-meta')).toContainText(meta);
      return board;
    },
    close: null,
  })),
  // The match page's commissioner tools (#267), on a series with a Waypoint game and one entered by hand: entering a
  // game by hand (and its "This game is" list), editing one, unreporting one, and reporting a Waypoint game to it; and
  // a forfeit asked for, waiting for its Confirm
  {
    // The replay's player: from above, since a runner has no graphics card for the others
    name: 'replay in full screen', role: 'player', path: '/match/0f8fad5b-d9cb-469f-a165-70867728950e', sheet: 'match-details',
    setup: openReplay,
    close: leaveReplay,
  },
  {
    name: 'replay in full screen, settings', role: 'player', path: '/match/0f8fad5b-d9cb-469f-a165-70867728950e', sheet: 'match-details',
    setup: async page => {
      const player = await openReplay(page);
      await player.getByRole('button', { name: 'Settings' }).click();
      await expect(player.getByRole('group', { name: 'View' })).toBeVisible();
      return player;
    },
    close: leaveReplay,
  },
  {
    name: 'replay in full screen, its keys', role: 'player', path: '/match/0f8fad5b-d9cb-469f-a165-70867728950e', sheet: 'match-details',
    setup: async page => {
      const player = await openReplay(page);
      await page.keyboard.press('h');
      await expect(player.getByRole('group', { name: 'Keys' })).toBeVisible();
      return player;
    },
    close: leaveReplay,
  },
  {
    name: 'match, enter a game by hand', role: 'admin', path: '/seasonmatch/31', sheet: 'match-commissioner',
    setup: openManualGameForm,
    close: page => cancelPanel(page, page.getByRole('form', { name: 'Manual game entry' })),
  },
  {
    name: 'match, enter a game by hand, new or replacing', role: 'admin', path: '/seasonmatch/31', sheet: 'match-commissioner',
    setup: async page => {
      const form = await openManualGameForm(page);
      await form.getByRole('combobox', { name: 'This game is' }).click();
      const listbox = page.getByRole('listbox');
      await expect(listbox.getByRole('option')).toHaveText(['A new game (game 3)', 'Replaces game 1 (from Waypoint)', 'Replaces game 2 (entered by hand)']);
      return listbox;
    },
  },
  {
    name: 'match, edit a game entered by hand', role: 'admin', path: '/seasonmatch/31', sheet: 'match-commissioner',
    setup: async page => {
      await showGame(page, 2);
      await page.getByRole('button', { name: 'Edit game 2' }).click();
      const form = page.getByRole('form', { name: 'Manual game entry' });
      await expect(form.getByRole('textbox', { name: 'Map' })).toHaveValue('Bazaar');
      return form;
    },
    close: page => cancelPanel(page, page.getByRole('form', { name: 'Manual game entry' })),
  },
  {
    name: 'match, unreport confirmation', role: 'admin', path: '/seasonmatch/31', sheet: 'match-commissioner',
    setup: openUnreportConfirmation,
    close: page => cancelPanel(page, page.getByRole('group', { name: 'Confirm unreporting game 2' })),
  },
  {
    name: 'match, report a Waypoint game: new or replacing', role: 'admin', path: '/seasonmatch/31', sheet: 'match-commissioner',
    setup: openReplaceChoice,
    close: page => cancelPanel(page, page.getByRole('group', { name: 'Is this a new game, or does it replace one?' })),
  },
  {
    name: 'match, forfeit confirmation', role: 'admin', path: '/seasonmatch/31', sheet: 'match-commissioner',
    parts: [HEADING, '.lobby-admin'],
    setup: async page => {
      await page.getByRole('button', { name: 'Home Team Forfeit' }).click();
      const panel = page.locator('.lobby-admin');
      await expect(panel).toContainText('The home team forfeits and the away team wins.');
      await expect(panel.getByRole('button', { name: 'Confirm' })).toBeVisible();
      return panel;
    },
    close: async page => {
      await page.locator('.lobby-admin').getByRole('button', { name: 'Cancel' }).click();
      await expect(page.getByRole('button', { name: 'Home Team Forfeit' })).toBeVisible();
    },
  },
  // Match 35, the same series once its games decided it (the server's decidedBy and canUndo): its Match report, and
  // Undo Result waiting for its Confirm
  {
    name: 'match, decided: undo confirmation', role: 'admin', path: '/seasonmatch/35', sheet: 'match-commissioner',
    parts: [HEADING, '.lobby-admin'],
    setup: async page => {
      await expect(page.locator('main h1')).toHaveText('Match report');
      await page.getByRole('button', { name: 'Undo Result' }).click();
      const panel = page.locator('.lobby-admin');
      await expect(panel).toContainText('This match goes back to undecided');
      return panel;
    },
    close: null,
  },
  // The Late League queue panel (#269) in the states the mock's status does not show (signed out and joinable it
  // shows on every page it is on): in the queue (joined from it), in a match, without a gamertag, and Late League off
  {
    name: 'Late League queue, joined', role: 'player', path: '/', sheet: 'home',
    parts: [HEADING, QUEUE_COUNT],
    setup: async page => {
      await page.route('**/api/queue/join', route => route.fulfill({ status: 200, contentType: 'application/json',
        body: JSON.stringify(typed('joinQueue', { ...QUEUE_STATUS, count: 7, inQueue: true })) }));
      const panel = page.locator('app-late-league-queue');
      await panel.getByRole('button', { name: 'Join the queue' }).click();
      await expect(panel.getByRole('button', { name: 'Leave the queue' })).toBeVisible();
      await expect(panel).toContainText('You have joined the Late League queue');
      return panel;
    },
    close: null,
  },
  {
    name: 'Late League queue, in a match', role: 'player', path: '/late-league', sheet: 'late-league',
    parts: [HEADING, QUEUE_COUNT],
    setup: async page => {
      const panel = await queueAs(page, { inMatch: true });
      await expect(panel).toContainText('You are in a Late League match.');
      return panel;
    },
    close: null,
  },
  {
    name: 'Late League queue, no gamertag', role: 'player', path: '/', sheet: 'home',
    parts: [HEADING, QUEUE_COUNT],
    setup: async page => {
      const panel = await queueAs(page, { hasGamertag: false });
      await expect(panel).toContainText('use /verify');
      return panel;
    },
    close: null,
  },
  {
    name: 'Late League queue, Late League off', role: 'player', path: '/late-league', sheet: 'late-league',
    parts: [HEADING, QUEUE_COUNT],
    setup: async page => {
      const panel = await queueAs(page, { open: false, count: 0 });
      await expect(panel).toContainText('Late League is off here.');
      return panel;
    },
    close: null,
  },
  {
    name: 'Late League queue, failed', role: 'player', path: '/', sheet: 'home',
    parts: [HEADING],
    setup: async page => {
      await page.route('**/api/queue', route => route.fulfill({ status: 500, body: '' }));
      await open(page, page.url().slice(SITE.length));
      const panel = page.locator('app-late-league-queue');
      await expect(panel).toContainText('The Late League queue could not be loaded.');
      return panel;
    },
    close: null,
  },
  // The Telemetry page (it opens on Overview, or on a trace from a link): its Logs tab, one level only, a log line
  // open, every line of one trace, its Traces tab, the failed ones only, and a span of a trace open
  {
    name: 'telemetry, logs', role: 'admin', path: '/sysadmin/telemetry', sheet: 'telemetry',
    parts: [HEADING, TABS, '.tm-log-line'],
    setup: async page => {
      await telemetryTab(page, 'Logs');
      const line = page.locator('.tm-log-line').first();
      await expect(line).toContainText('the Halo API answered 503');
      return line;
    },
    close: null,
  },
  {
    name: 'telemetry, logs, errors only', role: 'admin', path: '/sysadmin/telemetry', sheet: 'telemetry',
    parts: [HEADING, TABS, '.tm-log-line'],
    setup: async page => {
      await telemetryTab(page, 'Logs');
      const level = page.getByRole('button', { name: 'error', exact: true });
      await level.click();
      await expect(level).toHaveAttribute('aria-pressed', 'true');
      await expect(page.locator('.tm-log-line').first()).toBeVisible();
      return level;
    },
    close: null,
  },
  {
    // Not a dialog: a log line opened on the Logs tab, its properties and links to its trace
    name: 'telemetry, log line', role: 'admin', path: '/sysadmin/telemetry', sheet: 'telemetry',
    parts: [HEADING, TABS, '.tm-detail'],
    setup: openLogLine,
    close: null,
  },
  {
    name: 'telemetry, logs of one trace', role: 'admin', path: '/sysadmin/telemetry', sheet: 'telemetry',
    parts: [HEADING, TABS, '.tm-log-line'],
    setup: async page => {
      const detail = await openLogLine(page);
      await detail.getByRole('button', { name: 'Every line of the trace' }).click();
      const showAll = page.getByRole('button', { name: "Show every trace's lines" });
      await expect(showAll).toBeVisible();
      return showAll;
    },
    close: null,
  },
  {
    name: 'telemetry, traces', role: 'admin', path: '/sysadmin/telemetry', sheet: 'telemetry',
    parts: [HEADING, TABS],
    setup: async page => {
      await telemetryTab(page, 'Traces');
      const table = page.getByRole('region', { name: 'Traces', exact: true });
      await expect(table).toContainText('recurring/historical-refresh');
      return table;
    },
    close: null,
  },
  {
    name: 'telemetry, failed traces only', role: 'admin', path: '/sysadmin/telemetry', sheet: 'telemetry',
    parts: [HEADING, TABS],
    setup: async page => {
      await telemetryTab(page, 'Traces');
      const failedOnly = page.getByRole('button', { name: 'Failed only', exact: true });
      await failedOnly.click();
      await expect(failedOnly).toHaveAttribute('aria-pressed', 'true');
      const table = page.getByRole('region', { name: 'Traces', exact: true });
      await expect(table).toBeVisible();
      return table;
    },
    close: null,
  },
  {
    // Not a dialog: a span opened in a trace's waterfall (its attributes and its exception event)
    name: 'telemetry, trace span', role: 'admin', path: '/sysadmin/telemetry?trace=4bf92f3577b34da6a3ce929d0e0e4736', sheet: 'telemetry',
    parts: [HEADING, TABS, '.tm-detail'],
    setup: async page => {
      await page.locator('.tm-span').first().click();
      const detail = page.locator('.tm-detail');
      await expect(detail).toContainText('HttpRequestException');
      return detail;
    },
    close: null,
  },
  // The gamertag claims page: its Approved and Rejected tabs (it opens on Pending), and the possible duplicates found
  {
    name: 'gamertag claims, approved', role: 'admin', path: '/usermanagement/claims', sheet: 'gamertag-claims',
    parts: [HEADING, TABS],
    setup: page => showClaims(page, 'Approved', 'Old School'),
    close: null,
  },
  {
    name: 'gamertag claims, rejected', role: 'admin', path: '/usermanagement/claims', sheet: 'gamertag-claims',
    parts: [HEADING, TABS],
    setup: page => showClaims(page, 'Rejected', 'That was someone else'),
    close: null,
  },
  {
    name: 'gamertag claims, possible duplicates', role: 'admin', path: '/usermanagement/claims', sheet: 'gamertag-claims',
    parts: [HEADING, TABS],
    setup: async page => {
      await page.getByRole('button', { name: 'Find possible duplicates' }).click();
      // Its table (the section around it is a region of the same name)
      const table = page.locator('.claims-duplicates .hud-table-wrap');
      await expect(table).toContainText('OldSchool #1234');
      return table;
    },
    close: null,
  },
  {
    name: 'database backup, format list', role: 'admin', path: '/sysadmin/databasebackup', sheet: 'database-backup',
    setup: async page => {
      await page.getByRole('combobox', { name: 'Format' }).click();
      const listbox = page.getByRole('listbox');
      await expect(listbox).toContainText('PostgreSQL dump');
      return listbox;
    },
  },
  {
    name: 'database backup, server list', role: 'admin', path: '/sysadmin/databasebackup', sheet: 'database-backup',
    setup: async page => {
      await page.getByRole('combobox', { name: 'Server' }).click();
      const listbox = page.getByRole('listbox');
      await expect(listbox).toContainText('SQL Server');
      return listbox;
    },
  },
  // The calendars, scrolled to: a season's and a team's
  ...(['/season/12?tab=schedule', '/season/12/team/1'] as const).map((path): Overlay => ({
    name: path.includes('team') ? 'team, calendar' : 'schedule, calendar', role: 'player', path, sheet: path.includes('team') ? 'team' : 'season-schedule',
    parts: ['app-match-calendar'],
    setup: async page => {
      const calendar = page.locator('app-match-calendar');
      await expect(calendar.locator('.cal-match').first()).toBeVisible();
      await expect(calendar.getByRole('heading', { name: 'October 2026' })).toBeVisible();
      // The month's last match, so its weeks with matches are on the screenshots
      return calendar.locator('.cal-match').last();
    },
    close: null,
  })),
  // The season's schedule as a list of weeks, not on the calendar
  {
    name: 'schedule, list', role: 'player', path: '/season/12?tab=schedule', sheet: 'season-schedule',
    parts: [HEADING, TABS, '.sched-week'],
    setup: async page => {
      await page.getByRole('button', { name: 'List', exact: true }).click();
      const week = page.getByRole('region', { name: 'Week 1' });
      await expect(week).toContainText('Red Rampage');
      return week;
    },
    close: null,
  },
  // The season's schedule, as a commissioner edits it: its time pickers, the recommended times (and applying them,
  // waiting for its Confirm) and the Create Regular Season Matches dialog
  {
    name: 'schedule, editing', role: 'admin', path: '/season/12?tab=schedule', sheet: 'season-schedule',
    parts: [HEADING, TABS, '.sched-week'],
    setup: async page => {
      await page.getByRole('button', { name: 'Show Edit' }).click();
      const recommended = page.getByRole('region', { name: 'Recommended times', exact: true });
      await expect(recommended).toContainText('Sword Swallowers');
      return recommended;
    },
    close: null,
  },
  {
    name: 'schedule, applying the recommended times', role: 'admin', path: '/season/12?tab=schedule', sheet: 'season-schedule',
    parts: [HEADING, TABS, '.sched-week'],
    setup: async page => {
      await page.getByRole('button', { name: 'Show Edit' }).click();
      await page.getByRole('button', { name: 'Apply these times' }).click();
      const confirm = page.locator('app-schedule-list').getByRole('button', { name: 'Confirm' });
      await expect(confirm).toBeVisible();
      return confirm;
    },
    close: null,
  },
  {
    name: 'create matches dialog', role: 'admin', path: '/season/12?tab=schedule', sheet: 'season-schedule',
    setup: async page => {
      await page.getByRole('button', { name: 'Create Regular Season Matches' }).click();
      const dialog = page.getByRole('dialog');
      await expect(dialog).toBeVisible();
      return dialog;
    },
  },
  {
    name: 'schedule, match time picker', role: 'admin', path: '/season/12?tab=schedule', sheet: 'season-schedule',
    setup: async page => {
      await page.getByRole('button', { name: 'Show Edit' }).click();
      await page.locator('.sched-match__form mtx-datetimepicker-toggle button').first().click();
      const picker = page.locator('mtx-datetimepicker-content');
      await expect(picker).toBeVisible();
      return picker;
    },
  },
  {
    name: 'create bracket dialog', role: 'admin', path: '/season/12?tab=bracket', sheet: 'season-bracket',
    setup: async page => {
      await page.getByRole('button', { name: 'Create Bracket' }).click();
      const dialog = page.getByRole('dialog');
      await expect(dialog).toBeVisible();
      return dialog;
    },
  },
  // The season's Signups page as staff see it: adding, correcting and withdrawing a signup (and a withdrawal the server refuses)
  {
    name: 'signups, staff controls', role: 'admin', path: '/season/12/signups', sheet: 'signups',
    parts: [HEADING, TABS],
    setup: async page => {
      await expect(page.getByRole('button', { name: 'Add a signup' })).toBeVisible();
      const table = page.locator('.hud-table-wrap');
      // One set of a row's links shows at any size (up to 1100px they are under the player's name, above it in the Staff column): a second would be a strict-mode error here
      const correct = table.getByRole('button', { name: 'Correct the signup of Plasma Pete' });
      await expect(correct).toBeVisible();
      // and it is reachable without scrolling the table sideways
      const box = (await correct.boundingBox())!;
      expect(box.x).toBeGreaterThanOrEqual(0);
      expect(box.x + box.width, 'a row link is off the right of the screen').toBeLessThanOrEqual(page.viewportSize()!.width);
      return table;
    },
    close: null,
  },
  {
    name: 'signups, add a signup dialog', role: 'admin', path: '/season/12/signups', sheet: 'signups',
    setup: async page => {
      await page.getByRole('button', { name: 'Add a signup' }).click();
      const dialog = page.getByRole('dialog');
      await dialog.getByRole('textbox', { name: 'Player' }).fill('Master');
      await dialog.getByRole('button', { name: /MasterChief117/ }).first().click();
      await expect(dialog).toContainText('Willing to captain');
      return dialog;
    },
  },
  {
    name: 'signups, correct a signup dialog', role: 'admin', path: '/season/12/signups', sheet: 'signups',
    setup: async page => {
      await page.getByRole('button', { name: 'Correct the signup of MasterChief117' }).click();
      const dialog = page.getByRole('dialog');
      await expect(dialog).toContainText('Willing to captain');
      return dialog;
    },
  },
  {
    name: 'signups, withdraw choice', role: 'admin', path: '/season/12/signups', sheet: 'signups',
    setup: async page => {
      await page.getByRole('button', { name: 'Withdraw the signup of Plasma Pete' }).click();
      const dialog = page.getByRole('dialog');
      await expect(dialog).toContainText("Can't sign up again this season");
      await dialog.getByRole('textbox', { name: /Reason/ }).fill('No show to the first two games');
      return dialog;
    },
  },
  {
    name: 'signups, who cannot sign up again', role: 'admin', path: '/season/12/signups', sheet: 'signups',
    parts: [HEADING, TABS],
    setup: async page => {
      const list = page.getByRole('region', { name: "Can't sign up again" }).or(page.locator('section[aria-labelledby="signup-withdrawn"]'));
      await expect(list).toContainText('Needler Nan');
      await expect(list.getByRole('button', { name: 'Allow Needler Nan to sign up again' })).toBeVisible();
      return list;
    },
    close: null,
  },
  {
    name: 'signup form, withdrawn by staff', role: 'player', path: '/season/13/signupForm', sheet: 'signup',
    parts: [HEADING],
    setup: async page => {
      await page.route('**/api/seasons/13/signups/mine/status', route => route.fulfill({ status: 200, contentType: 'application/json',
        body: JSON.stringify({ cannotSignUpAgain: true, reason: 'No show to the first two games' }) }));
      // The page was drawn by the server, which asked the mock API itself; its calls are not the browser's. Leaving it and coming
      // back in the browser asks again, through the route above.
      await page.getByRole('link', { name: 'See who signed up' }).click();
      await expect(page).toHaveURL(/\/season\/13\/signups$/);
      await page.goBack();
      const note = page.getByText("can't sign up again this season");
      await expect(note).toBeVisible();
      await expect(page.getByText('No show to the first two games')).toBeVisible();
      return note;
    },
    close: null,
  },
  {
    name: 'signups, withdrawal refused', role: 'admin', path: '/season/12/signups', sheet: 'signups',
    parts: [HEADING, TABS],
    setup: async page => {
      await page.route('**/api/seasons/12/signups/1/withdraw', route => route.request().method() === 'POST'
        ? route.fulfill({ status: 409, contentType: 'application/problem+json', body: JSON.stringify({ title: 'Conflict', status: 409,
          detail: "That player is on one of the season's teams: take them off the roster first, then withdraw their signup." }) })
        : route.fallback());
      await page.getByRole('button', { name: 'Withdraw the signup of Plasma Pete' }).click();
      await page.getByRole('dialog').getByRole('button', { name: 'Withdraw', exact: true }).click();
      const refusal = page.getByRole('alert').filter({ hasText: 'take them off the roster first' });
      await expect(refusal).toBeVisible();
      return refusal;
    },
    close: null,
  },
  {
    name: 'seeds dialog', role: 'admin', path: '/season/12?tab=bracket', sheet: 'season-bracket',
    setup: async page => {
      await page.getByRole('button', { name: 'Set Seeds' }).click();
      const dialog = page.getByRole('dialog');
      await expect(dialog).toContainText('Red Rampage');
      return dialog;
    },
  },
  // A captain offers a trade from their team's page: the other teams' players to ask for
  {
    name: 'trade offer, the player to ask for', role: 'player', path: '/season/12/team/1', sheet: 'team',
    setup: async page => {
      await page.getByRole('combobox', { name: 'For', exact: true }).click();
      const options = page.getByRole('listbox');
      await expect(options).toContainText('Blue Bombers');
      await expect(options).not.toContainText('Red Rampage');
      return options;
    },
  },
  // The commissioner dashboard: its Overdue Matches tab (it opens on Pending Reschedules), processing a reschedule,
  // and the tooltip of its Discord thread button
  {
    name: 'commissioner dashboard, overdue matches', role: 'admin', path: '/commissioner-dashboard', sheet: 'commissioner-dashboard',
    parts: [HEADING, '.cd-metric'],
    setup: async page => {
      const tab = page.getByRole('tab', { name: /Overdue Matches/ });
      await tab.click();
      await expect(tab).toHaveAttribute('aria-selected', 'true');
      const table = page.getByRole('region', { name: 'Overdue matches', exact: true });
      await expect(table).toContainText('Sticky Situation');
      return table;
    },
    close: null,
  },
  {
    name: 'change roster dialog', role: 'admin', path: '/season/12/team/1', sheet: 'season-team',
    setup: async page => {
      await page.getByRole('button', { name: 'Change roster' }).click();
      const dialog = page.getByRole('dialog');
      await expect(dialog.getByRole('radio', { name: 'Add a player' })).toBeChecked();
      return dialog;
    },
  },
  {
    name: 'change roster dialog, a player who did not sign up', role: 'admin', path: '/season/12/team/1', sheet: 'season-team',
    setup: async page => {
      await page.getByRole('button', { name: 'Change roster' }).click();
      const dialog = page.getByRole('dialog');
      await dialog.getByRole('searchbox', { name: 'Search all players' }).fill('master');
      await dialog.getByRole('combobox', { name: 'Players found' }).click();
      await page.getByRole('option', { name: 'MasterChief117' }).click();
      await expect(dialog.getByText("They didn't sign up for this season.")).toBeVisible();
      return dialog;
    },
  },
  {
    name: 'change roster dialog, taking a player off', role: 'admin', path: '/season/12/team/1', sheet: 'season-team',
    setup: async page => {
      await page.getByRole('button', { name: 'Change roster' }).click();
      const dialog = page.getByRole('dialog');
      await dialog.getByRole('radio', { name: 'Take a player off' }).check();
      await expect(dialog.getByRole('combobox', { name: 'Why they leave' })).toBeVisible();
      return dialog;
    },
  },
  {
    name: 'process reschedule dialog', role: 'admin', path: '/commissioner-dashboard', sheet: 'commissioner-dashboard',
    setup: async page => {
      await page.getByRole('button', { name: 'Process' }).click();
      const dialog = page.getByRole('dialog');
      await expect(dialog).toBeVisible();
      return dialog;
    },
  },
  {
    name: 'reject-only reschedule dialog', role: 'admin', path: '/commissioner-dashboard', sheet: 'commissioner-dashboard',
    setup: async page => {
      await page.getByRole('button', { name: 'Reject' }).click();
      const dialog = page.getByRole('dialog');
      await expect(dialog).toContainText('This match already has a result.');
      return dialog;
    },
  },
  {
    name: 'Discord thread tooltip', role: 'admin', path: '/commissioner-dashboard', sheet: 'commissioner-dashboard',
    setup: async page => {
      await page.getByRole('button', { name: 'Create Discord thread' }).hover();
      const tooltip = page.locator('.mat-mdc-tooltip');
      await expect(tooltip).toBeVisible();
      return tooltip;
    },
    close: null, // a tooltip needs no Esc; the next navigation clears it
  },
  // User management: an action's tooltip, the note a password reset link leaves, and a user's lockout picker
  {
    name: 'user management tooltip', role: 'admin', path: '/usermanagement', sheet: 'user-management',
    setup: async page => {
      await page.getByRole('link', { name: 'EDIT', exact: true }).first().hover();
      const tooltip = page.locator('.mat-mdc-tooltip');
      await expect(tooltip).toBeVisible();
      return tooltip;
    },
    close: null,
  },
  {
    name: 'user management, password reset link', role: 'admin', path: '/usermanagement', sheet: 'user-management',
    setup: async page => {
      await page.getByRole('button', { name: /RESET PASSWORD/ }).first().click();
      const note = page.locator('mat-snack-bar-container');
      await expect(note).toContainText('Password reset link');
      return note;
    },
    close: null,
  },
  {
    name: 'edit user, lockout picker', role: 'admin', path: '/usermanagement/edituser/2', sheet: 'user-management',
    setup: async page => {
      await page.locator('mtx-datetimepicker-toggle button').first().click();
      const picker = page.locator('mtx-datetimepicker-content');
      await expect(picker).toBeVisible();
      return picker;
    },
  },
  {
    name: 'season editor, date picker', role: 'admin', path: '/seasonEdit/12', sheet: 'season-editor',
    setup: async page => {
      await page.locator('mtx-datetimepicker-toggle button').first().click();
      const picker = page.locator('mtx-datetimepicker-content');
      await expect(picker).toBeVisible();
      return picker;
    },
  },
  {
    name: 'season editor, copy-from list', role: 'admin', path: '/seasonEdit/12', sheet: 'season-editor',
    setup: async page => {
      await page.getByRole('combobox', { name: 'Copy from' }).click();
      const listbox = page.getByRole('listbox');
      await expect(listbox).toContainText('Winter Campaign');
      return listbox;
    },
  },
  {
    // Copy Rules ticked for a season that has rules of its own: the warning, and the box to replace them
    name: 'season editor, copy rules warning', role: 'admin', path: '/seasonEdit/12', sheet: 'season-editor',
    parts: [HEADING, 'section[aria-labelledby="season-copy"]'],
    setup: async page => {
      await page.getByRole('combobox', { name: 'Copy from' }).click();
      await page.getByRole('option', { name: 'Summer Smash' }).click();
      await page.getByRole('checkbox', { name: 'Copy Rules' }).check();
      const panel = page.locator('section[aria-labelledby="season-copy"]');
      await expect(panel.getByRole('alert')).toContainText('already has rules');
      return panel;
    },
    close: null,
  },
  {
    // Signed out in another tab while writing: the next read answers a visitor's empty draft, and the typed text stays
    name: 'season rules editor, signed out', role: 'admin', path: '/seasonRulesEdit/12', sheet: 'season-rules-editor',
    parts: ['text:app-season-rules-edit .hud-title', '.rules-unreadable', 'app-season-rules-edit app-rich-text-editor'],
    setup: async page => {
      await page.route('**/api/seasons/12/rules', route => route.request().method() === 'POST'
        ? route.fulfill({ status: 409, contentType: 'application/json', body: JSON.stringify({ title: 'Conflict', detail: 'The rules could not be saved.' }) })
        : route.fulfill({ status: 200, contentType: 'application/json', body: JSON.stringify({ seasonID: 12, isPublished: false, content: null, publishedAt: null, version: null }) }));
      await page.locator('app-rich-text-editor .ProseMirror').click();
      await page.keyboard.type('A rule written before signing out.');
      await page.getByRole('button', { name: 'Save changes' }).click();
      const notice = page.locator('.rules-unreadable');
      await expect(notice).toContainText('signed out');
      return notice;
    },
    close: null,
  },
  {
    // A save the server refused: its reason, in place, above the buttons
    name: 'season editor, save refused', role: 'admin', path: '/seasonEdit/12', sheet: 'season-editor',
    parts: [HEADING, '.save-error'],
    setup: async page => {
      await page.route('**/api/seasons/settings', route => route.request().method() === 'POST'
        ? route.fulfill({ status: 400, contentType: 'application/json', body: JSON.stringify({ title: 'Request refused', detail: 'This season already has rules, and copying replaces them with a draft.' }) })
        : route.fallback());
      await page.getByRole('button', { name: 'Save Season' }).click();
      const refused = page.locator('.save-error');
      await expect(refused).toContainText('already has rules');
      return refused;
    },
    close: null,
  },
  {
    name: 'availability, time picker', role: 'admin', path: '/seasonAvailability/12', sheet: 'season-editor',
    setup: async page => {
      await page.locator('mtx-datetimepicker-toggle button').first().click();
      const picker = page.locator('mtx-datetimepicker-content');
      await expect(picker).toBeVisible();
      return picker;
    },
  },
  {
    name: 'availability, day list', role: 'admin', path: '/seasonAvailability/12', sheet: 'season-editor',
    setup: async page => {
      await page.getByRole('combobox').first().click();
      const listbox = page.getByRole('listbox');
      await expect(listbox).toBeVisible();
      return listbox;
    },
  },
  // The historical import page: a job's panel (a guarded import with seasons to decide on), its failures and warnings
  // opened, and a VOD from the review list being linked to a season
  {
    // Not a dialog: the job panel the page opens above its jobs list
    name: 'historical import, job details', role: 'admin', path: '/sysadmin/historicalimport', sheet: 'historical-import',
    parts: [HEADING, '.hi-job'],
    setup: async page => {
      await page.getByRole('button', { name: 'Show job 41' }).click();
      const panel = page.locator('.hi-job');
      await expect(panel).toContainText('Needs review');
      return panel;
    },
    close: null,
  },
  {
    name: 'historical import, failures and warnings', role: 'admin', path: '/sysadmin/historicalimport', sheet: 'historical-import',
    parts: [HEADING, '.hi-job'],
    setup: async page => {
      await page.getByRole('button', { name: 'Show job 41' }).click();
      const details = page.locator('.hi-details');
      await details.locator('summary').click();
      await expect(details).toHaveAttribute('open', '');
      await expect(details).toContainText('stopped for review');
      return details;
    },
    close: null,
  },
  {
    name: 'VOD review, linking a VOD', role: 'admin', path: '/vod-review', sheet: 'historical-import',
    parts: [HEADING, '.vr-editor'],
    setup: async page => {
      await page.getByRole('button', { name: /^Link AGLA Playoffs/ }).click();
      const editor = page.locator('.vr-editor');
      await expect(editor.locator('.vr-team').first()).toBeVisible();
      return editor;
    },
    close: null,
  },
  // The Jobs page: the panel it opens under its list, of a job that runs and of one paused
  {
    name: 'jobs, job details', role: 'admin', path: '/sysadmin/jobs', sheet: 'jobs',
    parts: [HEADING, '.jb-detail'],
    setup: async page => {
      await page.getByRole('button', { name: 'Details of historical-refresh' }).click();
      const panel = page.locator('.jb-detail');
      await expect(panel).toContainText('Recent runs');
      return panel;
    },
    close: null,
  },
  {
    name: 'jobs, a paused job', role: 'admin', path: '/sysadmin/jobs', sheet: 'jobs',
    parts: [HEADING, '.jb-detail'],
    setup: async page => {
      await page.getByRole('button', { name: 'Details of xbox-placeholders' }).click();
      const panel = page.locator('.jb-detail');
      await expect(panel).toContainText('Paused on the Jobs page');
      return panel;
    },
    close: null,
  },
  // Lists of choices open: themed like the rest of the site
  { name: 'seasons, year list', role: 'player', path: '/seasons', sheet: 'seasons', setup: page => openList(page, 'Year') },
  { name: 'profile, picture list', role: 'player', path: '/profile/117', sheet: 'profile', setup: page => openList(page, 'What shows next to your name') },
  { name: 'new event, metric list', role: 'admin', path: '/late-league/events/new', sheet: 'late-league-event-form', setup: page => openList(page, 'Ranked by') },
  { name: 'blog editor, size list', role: 'admin', path: '/blog/new', sheet: 'blog-editor', setup: page => openList(page, 'Size') },
  {
    name: 'reschedule date picker', role: 'admin', path: '/reschedule-request/31', sheet: 'reschedule-request',
    setup: async page => {
      await page.locator('mat-datepicker-toggle button').click();
      const picker = page.locator('mat-datepicker-content');
      await expect(picker).toBeVisible();
      return picker;
    },
  },
];

/**
 * Closes an overlay opened by `Overlay.setup` and (except for a tooltip, `close: null`) checks it is
 * gone: Esc by default, or the overlay's own `close`.
 */
export async function closeOverlay(page: Page, overlay: Overlay, opened: Locator): Promise<void> {
  if (overlay.close === null)
    return;
  if (overlay.close) {
    // Its own close already checks the overlay is gone (the nav drawer stays in the DOM, just
    // hidden, so toHaveCount(0) below would never pass for it).
    await overlay.close(page);
    return;
  }
  await page.keyboard.press('Escape');
  await expect(opened).toHaveCount(0);
}

/**
 * Waits until the page is still, what a fixed wait used to guess at:
 *  - the web fonts in;
 *  - every chart brought near the screen (chartsNearScreen), as app-chart loads and draws only then;
 *  - every animation and transition finished (endless ones, such as a spinner, aside), two frames in so one that starts
 *    on the next frame is counted; past ANIMATIONS_MS it fails, naming the ones still going;
 *  - every chart drawn (app-chart's data-chart: ECharts draws and animates on its own clock, not as an animation the
 *    page lists), or failed to load, bringing near the screen any that came in below it meanwhile (its data loaded
 *    later, a tab opened), and then waiting for the animations again if it did; past ANIMATIONS_MS it fails, naming
 *    the charts still drawing;
 *  - the header laid out the same for STILL_FRAMES frames running: it measures its links again a few frames after the
 *    fonts or a sign-in (ResizeObserver, then a frame, then change detection), which is no animation, and on a slow
 *    runner later still. Past LAYOUT_FRAMES frames it fails: a header that keeps moving is a problem of its own.
 */
export async function settled(page: Page, limits: { animationsMs?: number; stillFrames?: number; layoutFrames?: number } = {}): Promise<void> {
  // The limits are for settled.spec.ts; every other test takes these
  const { animationsMs: ANIMATIONS_MS = 10_000, stillFrames: STILL_FRAMES = 10, layoutFrames: LAYOUT_FRAMES = 120 } = limits;
  await page.evaluate(() => document.fonts.ready);
  await page.evaluate(() => new Promise(done => requestAnimationFrame(() => requestAnimationFrame(done))));
  await chartsNearScreen(page, 0);
  await animationsDone(page, ANIMATIONS_MS);
  const charts = await chartsNearScreen(page, ANIMATIONS_MS);
  if (charts.drawing.length > 0)
    throw new Error(`The page did not settle in ${ANIMATIONS_MS} ms: still drawing ${charts.drawing.join('; ')}`);
  // Scrolling to a late chart can start animations of its own (rows fading in)
  if (charts.brought)
    await animationsDone(page, ANIMATIONS_MS);
  const still = await page.evaluate(([stillFrames, frames]) => new Promise<boolean>(done => {
    const layout = () => [innerWidth, ...Array.from(document.querySelectorAll('header.hud-header, header.hud-header *'), el => {
      const box = el.getBoundingClientRect();
      return `${box.x},${box.y},${box.width},${box.height}`;
    })].join(';');
    let last = layout(), same = 0, left = frames;
    const check = () => {
      const now = layout();
      same = now === last ? same + 1 : 0;
      last = now;
      if (same >= stillFrames)
        done(true);
      else if (--left <= 0)
        done(false);
      else
        requestAnimationFrame(check);
    };
    requestAnimationFrame(check);
  }), [STILL_FRAMES, LAYOUT_FRAMES]);
  if (!still)
    throw new Error(`The header was still moving after ${LAYOUT_FRAMES} frames`);
}

/** Waits for every animation and transition to finish (endless ones aside); past `ms` it fails, naming the ones going. */
async function animationsDone(page: Page, ms: number): Promise<void> {
  try {
    await page.waitForFunction(() => document.getAnimations().every(animation =>
      !(animation.pending || animation.playState === 'running') || animation.effect?.getComputedTiming().iterations === Infinity),
      undefined, { timeout: ms });
  } catch (error) {
    // Anything but the timeout (the page navigated away, say) is that error, as it is
    if (!(error instanceof Error) || error.name !== 'TimeoutError')
      throw error;
    const going = await stillAnimating(page).catch(() => ['(the page could not be asked)']);
    // Done right at the timeout: settled after all
    if (going.length > 0)
      throw new Error(`The page did not settle in ${ms} ms: still animating ${going.join(', ')}`, { cause: error });
  }
}

/**
 * Scrolls each chart waiting to come near the screen (app-chart's data-chart="waiting") into view, a frame at a time
 * until it starts to draw (the browser says so on a frame), then back to where the page was (every box it scrolled:
 * the site's content scrolls in its own box, not only the page), so a test or a full-page screenshot sees every chart
 * drawn. With `waitMs`, it keeps doing so, a frame at a time, for charts that come in later, until every chart is drawn
 * or failed or `waitMs` has gone by. Returns the charts still not drawn (by label) and whether it scrolled to any. One
 * that can't be scrolled to (hidden) is left, for settled() to name.
 */
function chartsNearScreen(page: Page, waitMs: number): Promise<{ drawing: string[]; brought: boolean }> {
  return page.evaluate(async ms => {
    const end = performance.now() + ms;
    const frame = () => new Promise(done => requestAnimationFrame(done));
    let brought = false;
    const bring = async () => {
      const waiting = [...document.querySelectorAll<HTMLElement>('app-chart[data-chart="waiting"]')]
        .filter(chart => chart.getClientRects().length > 0);
      if (waiting.length === 0)
        return;
      brought = true;
      // Where each box around a chart is scrolled to, the page's own (scrollingElement) among them
      const scrolled = new Map<Element, [number, number]>();
      for (const chart of waiting)
        for (let box = chart.parentElement; box; box = box.parentElement)
          if (!scrolled.has(box))
            scrolled.set(box, [box.scrollLeft, box.scrollTop]);
      for (const chart of waiting) {
        chart.scrollIntoView({ block: 'center', behavior: 'instant' });
        for (let frames = 0; frames < 30 && chart.dataset['chart'] === 'waiting'; frames++)
          await frame();
      }
      for (const [box, [left, top]] of scrolled)
        box.scrollTo({ left, top, behavior: 'instant' });
      await frame();
    };
    const notDrawn = () => [...document.querySelectorAll('app-chart:not([data-chart="drawn"]):not([data-chart="failed"])')]
      .map(chart => chart.getAttribute('aria-label')?.slice(0, 60) ?? 'a chart');
    await bring();
    let drawing = notDrawn();
    while (drawing.length > 0 && performance.now() < end) {
      await frame();
      await bring();
      drawing = notDrawn();
    }
    return { drawing, brought };
  }, waitMs);
}

/** The animations still going, each with what it runs on (tag and classes), for settled()'s error. */
function stillAnimating(page: Page): Promise<string[]> {
  // The same test as the wait in settled() (each runs in the page, so neither can share the other's function): an
  // endless one, such as a spinner, holds nothing up and is not named
  return page.evaluate(() => document.getAnimations()
    .filter(animation => (animation.pending || animation.playState === 'running') && animation.effect?.getComputedTiming().iterations !== Infinity)
    .map(animation => {
      const name = (animation as CSSAnimation).animationName ?? (animation as CSSTransition).transitionProperty ?? (animation.id || 'animation');
      const target = (animation.effect as KeyframeEffect | null)?.target;
      if (!target)
        return name;
      // getAttribute: an SVG element's className is an object, not its classes
      const classes = (target.getAttribute('class') ?? '').trim().split(/\s+/).filter(Boolean).map(c => '.' + c).join('');
      return `${name} on ${target.tagName.toLowerCase()}${classes}`;
    }));
}
