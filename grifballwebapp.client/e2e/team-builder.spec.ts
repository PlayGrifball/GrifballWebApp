import { expect, test, type Locator, type Page } from '@playwright/test';
import type { TeamResponseDto, TeamsPlayerDto } from '../src/generated/api/models';
import { typed } from './mockApi.mts';

// End-to-end drag and drop on the team builder (/season/:seasonID/draft).
//
// The backend is fully mocked with page.route and synthetic data. Every drop
// in the team builder is persisted immediately by a POST to /api/seasons/{seasonID}/draft/*, so
// the tests assert both what the page shows and the payload it sends.
// ngx-drag-drop uses native HTML5 drag and drop. The drag() helper below uses real
// pointer input (mouse down, stepped moves, mouse up); Playwright's Chromium turns
// that into native dragstart/dragover/drop events carrying a real DataTransfer, so
// no events are synthesized. (locator.dragTo() works as well.)

const SEASON_ID = 7;

// The drag helper moves the raw mouse, which cannot scroll the app's inner scroll container:
// keep the whole board (header, season tabs, teams and pool) on screen.
test.use({ viewport: { width: 1280, height: 1200 } });

type Player = TeamsPlayerDto;
type Team = TeamResponseDto;
interface Call { path: string; body: unknown }

const player = (personID: number, name: string, round: number | null = null): Player =>
  ({ name, personID, pick: round, round, region: null });

function seed(): { teams: Team[]; pool: Player[] } {
  return {
    teams: [
      { teamID: 1, teamName: 'Red Team', captain: { name: 'Captain Red', personID: 201, order: 1, region: null }, players: [player(301, 'Player Pat', 1), player(302, 'Player Quinn', 2)] },
      { teamID: 2, teamName: 'Blue Team', captain: { name: 'Captain Blue', personID: 202, order: 2, region: null }, players: [] },
    ],
    pool: [player(101, 'Pool Alex'), player(102, 'Pool Blair'), player(103, 'Pool Casey')],
  };
}

/** Logs in as a synthetic commissioner and mocks every API and SignalR call the page makes. */
async function openTeamBuilder(page: Page, opts: { captainsLocked?: boolean; draftOver?: boolean; refuse?: string } = {}): Promise<Call[]> {
  const data = seed();
  const calls: Call[] = [];

  // Keep the run hermetic: index.html pulls Google Fonts and a jsDelivr script that the
  // team builder doesn't need, and a slow CDN would otherwise stall the page's load event.
  await page.route(url => url.hostname !== '127.0.0.1', route => route.abort());

  // The Teams SignalR hub is not available: its WebSocket is closed at once, the page logs it and
  // keeps working (the hub only pushes other users' changes).
  await page.route('**/hub/**', route => route.fulfill({ status: 404, body: '' }));
  await page.routeWebSocket(/\/hub\//, ws => ws.close());

  await page.route('**/api/**', async route => {
    const request = route.request();
    const path = new URL(request.url()).pathname;
    const json = (body: unknown) => route.fulfill({ status: 200, contentType: 'application/json', body: JSON.stringify(body) });

    // Signed in (the session cookie the browser would have)
    if (path === '/api/identity/me') {
      return json(typed('me', { isSysAdmin: false, isCommissioner: true, isWriter: false, isPlayer: false, displayName: 'E2E Organizer', userID: 999 }));
    }
    if (path === '/api/identity/antiforgery-token') return json(typed('antiforgery', { token: 'e2e-xsrf' }));
    // As the API: every change from a cookie session carries the antiforgery token
    if (request.method() !== 'GET' && request.headers()['x-xsrf-token'] !== 'e2e-xsrf')
      return route.fulfill({ status: 400, headers: { 'X-Antiforgery-Rejected': 'true' }, body: '' });
    if (path === `/api/seasons/${SEASON_ID}/draft/teams`) return json(typed('getTeams', data.teams));
    if (path === `/api/seasons/${SEASON_ID}/draft/player-pool`) return json(typed('getPlayerPool', data.pool));
    if (path === `/api/seasons/${SEASON_ID}/draft/captains/locked`) return json(typed('areCaptainsLocked', opts.captainsLocked ?? true));
    if (path === `/api/seasons/${SEASON_ID}/draft/over`) return json(typed('isDraftOver', opts.draftOver ?? false));
    if (path === `/api/seasons/${SEASON_ID}/draft/ending`) return json('ForGood'); // the API's JSON for the enum: a string
    if (path.startsWith(`/api/seasons/${SEASON_ID}/draft/`) && request.method() === 'POST') {
      const body = request.postDataJSON();
      calls.push({ path, body });
      // TeamService rejects with a message (e.g. not your turn), which GlobalExceptionHandler
      // sends as ProblemDetails; nothing changes on the server.
      if (opts.refuse)
        return route.fulfill({ status: 400, contentType: 'application/problem+json', body: JSON.stringify({ title: 'Request refused', status: 400, detail: opts.refuse }) });
      // Like TeamService.AddCaptain: the new team is named after the captain's signup, and the
      // response carries that name (CaptainAddedResponseDto).
      if (path === `/api/seasons/${SEASON_ID}/draft/captains`) {
        const captain = data.pool.find(p => p.personID === body.personID)!;
        return json(typed('addCaptain', { teamID: 90 + captain.personID, teamName: `${captain.name.replace('Pool ', '')} Crew` }));
      }
      return json({});
    }
    // Anything else (toolbar commit info, sidebar, ...) is irrelevant here.
    return route.fulfill({ status: 404, body: '' });
  });

  await page.goto(`/season/${SEASON_ID}/draft`);
  await expect(teamCard(page, 'Red Team')).toBeVisible();
  // A draft that is over shows no pool: nothing to wait for there
  if (!opts.draftOver)
    await expect(poolItem(page, 'Pool Alex')).toBeVisible();
  return calls;
}

const teamsZone = (page: Page) => page.locator('div.dndList');
const poolZone = (page: Page) => page.locator('mat-list.dndList');
const teamCard = (page: Page, teamName: string) =>
  page.locator('mat-card.item:not(.dndPlaceholder)').filter({ has: page.locator('mat-card-title', { hasText: teamName }) });
// A team is dragged by its header: the middle of the card can be one of its players, depending on the font.
const teamTitle = (page: Page, teamName: string) => teamCard(page, teamName).locator('mat-card-header');
const playersArea = (page: Page, teamName: string) => teamCard(page, teamName).locator('.players-area');
const teamPlayer = (page: Page, teamName: string, name: string) => playersArea(page, teamName).locator('> div', { hasText: name });
const poolItem = (page: Page, name: string) => page.locator('mat-list-item.player-pool-item', { hasText: name });

async function teamTitles(page: Page): Promise<string[]> {
  return (await page.locator('mat-card.item:not(.dndPlaceholder) mat-card-title').allTextContents()).map(t => t.trim());
}
async function rosterOf(page: Page, teamName: string): Promise<string[]> {
  return (await playersArea(page, teamName).locator('> div').allTextContents()).map(t => t.trim());
}
async function poolNames(page: Page): Promise<string[]> {
  return (await page.locator('mat-list-item.player-pool-item').allTextContents()).map(t => t.trim()).filter(t => t !== '***');
}

/**
 * Real pointer drag: press on the source, move in small steps, release over the target
 * (its center, or `at` relative to its top-left corner). Chromium turns this into native
 * dragstart/dragenter/dragover/drop events with a real DataTransfer.
 */
async function drag(source: Locator, target: Locator, at?: { x: number; y: number }): Promise<void> {
  const from = (await source.boundingBox())!;
  const page = source.page();
  await page.mouse.move(from.x + from.width / 2, from.y + from.height / 2);
  await page.mouse.down();
  await page.mouse.move(from.x + from.width / 2 + 5, from.y + from.height / 2 + 5, { steps: 5 });
  const to = (await target.boundingBox())!;
  await page.mouse.move(to.x + (at?.x ?? to.width / 2), to.y + (at?.y ?? to.height / 2), { steps: 10 });
  await page.mouse.up();
}

async function waitForCalls(calls: Call[], count: number): Promise<void> {
  await expect.poll(() => calls.length, { message: `expected ${count} API call(s), got ${JSON.stringify(calls)}` }).toBe(count);
}

test('drafts a pool player onto a team', async ({ page }) => {
  const calls = await openTeamBuilder(page);

  await drag(poolItem(page, 'Pool Blair'), playersArea(page, 'Blue Team'));

  await expect.poll(() => rosterOf(page, 'Blue Team')).toEqual(['1 Pool Blair']);
  await expect.poll(() => poolNames(page)).toEqual(['Pool Alex', 'Pool Casey']);
  await waitForCalls(calls, 1);
  expect(calls[0]).toEqual({ path: `/api/seasons/${SEASON_ID}/draft/picks`, body: { seasonID: SEASON_ID, captainID: 202, personID: 102 } });
});

test('moves a drafted player from one team to another', async ({ page }) => {
  const calls = await openTeamBuilder(page);

  await drag(teamPlayer(page, 'Red Team', 'Player Quinn'), playersArea(page, 'Blue Team'));

  await expect.poll(() => rosterOf(page, 'Blue Team')).toEqual(['1 Player Quinn']);
  await expect.poll(() => rosterOf(page, 'Red Team')).toEqual(['1 Player Pat']);
  await waitForCalls(calls, 1);
  expect(calls[0]).toEqual({
    path: `/api/seasons/${SEASON_ID}/draft/players/move`,
    body: { seasonID: SEASON_ID, previousCaptainID: 201, newCaptainID: 202, personID: 302, roundNumber: 1 },
  });
});

test('moves a pick to the end of its own team (intended: picks are not reordered mid-list)', async ({ page }) => {
  const calls = await openTeamBuilder(page);

  // Intended behavior: re-dropping a pick on its own team moves it to the last round.
  // The players area deliberately has no placeholder, so a drop never carries an
  // insertion index and the pick is appended.
  await drag(teamPlayer(page, 'Red Team', 'Player Pat'), playersArea(page, 'Red Team'));

  await expect.poll(() => rosterOf(page, 'Red Team')).toEqual(['1 Player Quinn', '2 Player Pat']);
  await waitForCalls(calls, 1);
  expect(calls[0]).toEqual({
    path: `/api/seasons/${SEASON_ID}/draft/players/move`,
    body: { seasonID: SEASON_ID, previousCaptainID: 201, newCaptainID: 201, personID: 301, roundNumber: 2 },
  });
});

test('returns a drafted player to the pool', async ({ page }) => {
  const calls = await openTeamBuilder(page);

  await drag(teamPlayer(page, 'Red Team', 'Player Pat'), poolZone(page));

  await expect.poll(() => rosterOf(page, 'Red Team')).toEqual(['1 Player Quinn']);
  await expect.poll(() => poolNames(page)).toContain('Player Pat');
  await waitForCalls(calls, 1);
  expect(calls[0]).toEqual({ path: `/api/seasons/${SEASON_ID}/draft/players/remove`, body: { seasonID: SEASON_ID, captainID: 201, personID: 301 } });
});

test('makes a pool player a captain when captains are unlocked', async ({ page }) => {
  const calls = await openTeamBuilder(page, { captainsLocked: false });

  await drag(poolItem(page, 'Pool Casey'), teamsZone(page));

  // Shown at once with a placeholder name, then with the name the server answered with (no reload).
  await expect.poll(() => teamTitles(page)).toEqual(['1 - Red Team', '2 - Blue Team', '3 - Casey Crew']);
  await expect.poll(() => poolNames(page)).toEqual(['Pool Alex', 'Pool Blair']);
  await waitForCalls(calls, 1);
  expect(calls[0]).toEqual({ path: `/api/seasons/${SEASON_ID}/draft/captains`, body: { seasonID: SEASON_ID, personID: 103, orderNumber: 3 } });
});

test('reorders the captains\' pick order when captains are unlocked', async ({ page }) => {
  const calls = await openTeamBuilder(page, { captainsLocked: false });

  // Drop Blue on the leading edge of Red, i.e. in front of it.
  await drag(teamTitle(page, 'Blue Team'), teamCard(page, 'Red Team'), { x: 5, y: 20 });

  await expect.poll(() => teamTitles(page)).toEqual(['1 - Blue Team', '2 - Red Team']);
  await waitForCalls(calls, 1);
  expect(calls[0]).toEqual({ path: `/api/seasons/${SEASON_ID}/draft/captains/resort`, body: { seasonID: SEASON_ID, personID: 202, orderNumber: 1 } });
});

test('returns a captain and their picks to the pool when captains are unlocked', async ({ page }) => {
  const calls = await openTeamBuilder(page, { captainsLocked: false });

  await drag(teamTitle(page, 'Red Team'), poolZone(page));

  await expect.poll(() => teamTitles(page)).toEqual(['1 - Blue Team']);
  await expect.poll(async () => (await poolNames(page)).sort()).toEqual(['Captain Red', 'Player Pat', 'Player Quinn', 'Pool Alex', 'Pool Blair', 'Pool Casey']);
  await waitForCalls(calls, 1);
  expect(calls[0]).toEqual({ path: `/api/seasons/${SEASON_ID}/draft/captains/remove`, body: { seasonID: SEASON_ID, personID: 201 } });
});

test('does not let teams be dragged while captains are locked', async ({ page }) => {
  const calls = await openTeamBuilder(page, { captainsLocked: true });

  await expect(teamCard(page, 'Blue Team')).toHaveAttribute('draggable', 'false');
  await drag(teamTitle(page, 'Blue Team'), teamCard(page, 'Red Team'));

  await expect.poll(() => teamTitles(page)).toEqual(['1 - Red Team', '2 - Blue Team']);
  expect(calls).toEqual([]);
});

test('puts the draft back and says why when the server refuses a pick', async ({ page }) => {
  const calls = await openTeamBuilder(page, { refuse: 'It is not your turn to be making a draft pick' });

  await drag(poolItem(page, 'Pool Blair'), playersArea(page, 'Blue Team'));

  await waitForCalls(calls, 1);
  await expect(page.getByText('Draft change not saved: It is not your turn to be making a draft pick')).toBeVisible();
  await expect.poll(() => rosterOf(page, 'Blue Team')).toEqual([]);
  await expect.poll(() => poolNames(page)).toEqual(['Pool Alex', 'Pool Blair', 'Pool Casey']);
});

test('says the draft is over and lets nothing be dragged once it is', async ({ page }) => {
  const calls = await openTeamBuilder(page, { draftOver: true });

  await expect(page.getByText('The draft is over, so this board no longer changes any team.')).toBeVisible();
  await expect(page.getByRole('link', { name: 'Teams & Rosters' }).last()).toHaveAttribute('href', `/season/${SEASON_ID}/teams`);
  // The pool and the helper's suggested picks are not shown: no one picks next
  await expect(page.getByRole('heading', { name: 'Draft Pool' })).toHaveCount(0);
  await expect(poolItem(page, 'Pool Blair')).toHaveCount(0);
  expect(calls).toEqual([]);
});
