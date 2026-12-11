import { expect, test, type Page } from '@playwright/test';
import { META, SESSION_COOKIE, signIn } from './mockApi.mts';

// The public pages are rendered on the server (src/server.ts, src/app/app.routes.server.ts) and
// then taken over by the app in the browser (hydration). On localhost, which the server renders
// for, with its API answered from e2e/mockApi.mts (e2e/serve.mjs): as a visitor, or as the role
// the session cookie names.

const SITE = `http://localhost:${process.env.E2E_PORT ?? 4300}`;

const PAGES = [
  { path: '/', title: 'Play Grifball', content: '.home-hero h1', text: 'Winter Campaign', data: ['/api/events', '/api/seasons'] },
  { path: '/season/12', title: 'Autumn Brawl · Play Grifball', content: 'app-team-standings', text: 'Red Rampage', data: ['/api/seasons/12/summary', '/api/seasons/12/standings', '/api/seasons/12/matches/scheduled'] },
  { path: '/season/12?tab=schedule', title: 'Autumn Brawl · Play Grifball', content: '.sched-match', text: 'Gravity Wells', data: ['/api/seasons/12/matches/scheduled', '/api/seasons/12/matches/unscheduled'] },
  { path: '/season/5/leaderboards', title: 'Summer League 2010 – Pro · Leaderboards · Play Grifball', content: 'app-season-leaderboards .lb-card', text: 'Legendary', data: ['/api/seasons/5/summary', '/api/seasons/5/player-stats'] },
  { path: '/seasonmatch/31', title: 'Red Rampage vs Blue Bombers · Play Grifball', content: '.lobby-player', text: 'Blue Bombers', data: ['/api/season-matches/31'] },
  { path: '/match/0f8fad5b-d9cb-469f-a165-70867728950e', title: 'Red Rampage 5–3 Blue Bombers · Play Grifball', content: '.md-player', text: 'Red Rampage', data: ['/api/matches/0f8fad5b-d9cb-469f-a165-70867728950e'] },
  { path: '/profile/117', title: 'MasterChief117 · Play Grifball', content: '.profile-card', text: 'MasterChief117', data: ['/api/users/117/gamertag', '/api/users/117/stats', '/api/users/117/commendations', '/api/users/117/deployment-history'] },
  { path: '/leaderboards', title: 'Leaderboards · Play Grifball', content: 'app-leaderboards .hud-lb-card', text: 'Legendary', data: ['/api/leaderboards'] },
  { path: '/history/team/1', title: 'Red Rampage · Team History · Play Grifball', content: '.history-season', text: 'Summer Smash', data: ['/api/teams/1/history'] },
  { path: '/late-league', title: 'Late League · Play Grifball', content: 'app-late-league table.board', text: 'Late League Season 3', data: ['/api/late-league/queue', '/api/late-league/seasons', '/api/late-league/events'] },
  { path: '/late-league/3', title: 'Late League · Play Grifball', content: 'app-late-league table.board', text: 'MasterChief117', data: ['/api/late-league/seasons/3'] },
  { path: '/late-league/events/1', title: 'Late League event · Play Grifball', content: 'app-late-league-event table.board', text: 'MasterChief117', data: ['/api/late-league/events/1'] },
] as const;

/** Keeps the run hermetic, and lists the API calls the browser makes and what it logs as an error. */
async function watch(page: Page): Promise<{ calls: string[], errors: string[] }> {
  const calls: string[] = [];
  const errors: string[] = [];
  await page.route(url => url.hostname !== 'localhost', route => route.abort());
  // The hubs' negotiate and WebSocket go to e2e/serve.mjs, which answers them (e2e/hubMock.mts)
  page.on('request', request => {
    const url = new URL(request.url());
    if (url.pathname.startsWith('/api/'))
      calls.push(url.pathname);
  });
  page.on('console', message => {
    if (message.type() === 'error')
      errors.push(message.text());
  });
  page.on('pageerror', error => errors.push(error.message));
  return { calls, errors };
}

for (const { path, content, text } of PAGES) {
  test(`${path} has its content in the page the server sends`, async ({ browser }) => {
    // Without scripts, only what the server rendered is there
    const context = await browser.newContext({ javaScriptEnabled: false });
    const page = await context.newPage();
    const response = await page.goto(SITE + path);

    expect(response?.status()).toBe(200);
    await expect(page.locator(content).first()).toBeVisible();
    await expect(page.locator('main')).toContainText(text);
    await context.close();
  });
}

for (const { path, title } of PAGES) {
  test(`${path} is titled and addressed as itself in the page the server sends`, async ({ browser }) => {
    // Crawlers and link previews read the tags the server wrote (src/app/shared/pageMeta.ts)
    const context = await browser.newContext({ javaScriptEnabled: false });
    const page = await context.newPage();
    await page.goto(SITE + path);
    // The public site's address, whichever host served it
    const address = 'https://grifball.xyz' + new URL(SITE + path).pathname;

    await expect(page).toHaveTitle(title);
    await expect(page.locator('link[rel="canonical"]')).toHaveAttribute('href', address);
    await expect(page.locator('meta[property="og:url"]')).toHaveAttribute('content', address);
    await expect(page.locator('meta[property="og:title"]')).toHaveAttribute('content', title);
    await context.close();
  });
}

for (const { path, content, data } of PAGES) {
  test(`${path} is taken over by the app without errors or fetching its data again`, async ({ page }) => {
    const { calls, errors } = await watch(page);
    await page.goto(SITE + path);
    await expect(page.locator(content).first()).toBeVisible();
    await page.waitForLoadState('networkidle');

    // The server's answers came with the page (HttpClient's transfer cache)
    for (const url of data)
      expect(calls, url).not.toContain(url);
    // No hydration mismatch (NG05xx) or any other error
    expect(errors).toEqual([]);
  });
}

/**
 * Content the server rendered that the app keeps as it takes the page over: the same elements, never removed and
 * drawn again (a flash of the page's loading state, and a layout shift). The first five are loaded with rxResource;
 * the last two with a subscription, as the comparison.
 */
const KEPT = [
  { path: '/match/0f8fad5b-d9cb-469f-a165-70867728950e', content: '.md-player' },
  { path: '/season/12', content: 'app-team-standings td' },
  { path: '/season/12', content: '.week-card' },
  { path: '/season/5/leaderboards', content: 'app-season-leaderboards .lb-card' },
  { path: '/late-league', content: 'app-late-league table.board' },
  { path: '/late-league/3', content: 'app-late-league table.board' },
  { path: '/seasonmatch/31', content: '.lobby-player' },
  { path: '/history/team/1', content: '.history-season' },
] as const;

type Removals = { removedServerContent: string[] };

for (const { path, content } of KEPT) {
  test(`${path} keeps the server's ${content} as the app takes over`, async ({ page }) => {
    await watch(page);
    // Watching from before the page's first byte: anything matching that is taken out of the DOM
    await page.addInitScript(selector => {
      const removed: string[] = [];
      (window as unknown as Removals).removedServerContent = removed;
      new MutationObserver(mutations => {
        for (const mutation of mutations)
          for (const node of Array.from(mutation.removedNodes))
            if (node instanceof Element && (node.matches(selector) || node.querySelector(selector) !== null))
              removed.push(node.outerHTML.slice(0, 120));
      }).observe(document, { childList: true, subtree: true });
    }, content);

    await page.goto(SITE + path);
    await expect(page.locator(content).first()).toBeVisible();
    await page.waitForLoadState('networkidle');

    expect(await page.evaluate(() => (window as unknown as Removals).removedServerContent)).toEqual([]);
  });
}

const cookie = (role: 'player' | 'admin') => ({ Cookie: `theme=x; ${SESSION_COOKIE}=${role}` });
/** The name in the header of a rendered page, or null for a visitor's. */
const headerName = (html: string) => /class="hud-user__name"[^>]*>([^<]*)</.exec(html)?.[1].trim() ?? null;

test('a signed-in user\'s page is rendered as theirs, and is private and never cached', async ({ request }) => {
  const response = await request.get(SITE + '/seasonmatch/31', { headers: cookie('admin') });

  expect(response.status()).toBe(200);
  const html = await response.text();
  // Their name in the header and the commissioner tools, in the HTML itself
  expect(headerName(html)).toBe(META.admin.displayName);
  expect(html).toContain('Home Team Forfeit');
  expect(response.headers()['cache-control']).toBe('private, no-store');
  expect(response.headers()['vary']).toMatch(/(^|,\s*)Cookie(,|$)/i);
});

test('a visitor\'s page has no one\'s name, and is checked on every visit as before', async ({ request }) => {
  const response = await request.get(SITE + '/seasonmatch/31');

  const html = await response.text();
  expect(html).toContain('Blue Bombers');
  expect(headerName(html)).toBeNull();
  expect(html).not.toContain(META.admin.displayName);
  expect(html).not.toContain('Home Team Forfeit');
  expect(response.headers()['cache-control']).toBe('no-cache');
  // Varies by Cookie too: a cache that kept it must not hand it to someone signed in
  expect(response.headers()['vary']).toMatch(/(^|,\s*)Cookie(,|$)/i);
});

test('two users each get their own page', async ({ request }) => {
  const [player, admin] = await Promise.all([
    request.get(SITE + '/seasonmatch/31', { headers: cookie('player') }).then(r => r.text()),
    request.get(SITE + '/seasonmatch/31', { headers: cookie('admin') }).then(r => r.text()),
  ]);

  expect(headerName(player)).toBe(META.player.displayName);
  expect(player).not.toContain(META.admin.displayName);
  expect(player).not.toContain('Home Team Forfeit');
  expect(headerName(admin)).toBe(META.admin.displayName);
  expect(admin).toContain('Home Team Forfeit');
});

test('a signed-in user\'s page is taken over without the header changing, asking again or errors', async ({ page }) => {
  await signIn(page.context(), 'admin');
  // Notes any time the signed-in header leaves the page (as it would if the app drew a visitor's first)
  await page.addInitScript(() => {
    const seen = { removed: 0 };
    (window as unknown as { userHeader: typeof seen }).userHeader = seen;
    new MutationObserver(records => {
      for (const record of records)
        for (const node of record.removedNodes)
          if (node instanceof Element && (node.matches('.hud-user') || node.querySelector('.hud-user')))
            seen.removed++;
    }).observe(document, { childList: true, subtree: true });
  });
  const { calls, errors } = await watch(page);

  await page.goto(SITE + '/seasonmatch/31');

  await expect(page.locator('.hud-user__name')).toHaveText(META.admin.displayName);
  await expect(page.getByRole('button', { name: 'Home Team Forfeit' })).toBeVisible();
  await page.waitForLoadState('networkidle');
  expect(await page.evaluate(() => (window as unknown as { userHeader: { removed: number } }).userHeader.removed)).toBe(0);
  // Who is signed in came with the page, as did the page's data
  expect(calls).not.toContain('/api/identity/me');
  expect(calls).not.toContain('/api/season-matches/31');
  expect(errors).toEqual([]);
});

test('an unknown page is the not-found page, with status 404', async ({ page }) => {
  const response = await page.goto(SITE + '/no-such-page');
  expect(response?.status()).toBe(404);
});

test('pages for signed-in users are rendered on the server too, as that user', async ({ browser }) => {
  const context = await browser.newContext({ javaScriptEnabled: false });
  await signIn(context, 'admin');
  const page = await context.newPage();

  const response = await page.goto(SITE + '/usermanagement');

  await expect(page.locator('app-user-management')).toBeAttached();
  await expect(page.locator('app-user-management')).toContainText('MasterChief117');
  expect(response?.headers()['cache-control']).toBe('private, no-store');
  await context.close();
});

for (const path of ['/seasonManager', '/usermanagement', '/usermanagement/createuser', '/season/13/signupForm', '/season/13/draft', '/season/12/teams', '/reschedule-request/31',
  '/sysadmin/databasebackup', '/sysadmin/telemetry']) {
  test(`${path} is rendered for a signed-in commissioner and taken over without errors`, async ({ page }) => {
    await signIn(page.context(), 'admin');
    const { errors } = await watch(page);

    const response = await page.goto(SITE + path);

    expect(response?.status()).toBe(200);
    expect(response?.headers()['cache-control']).toBe('private, no-store');
    expect(await response!.text()).toMatch(/<app-root[^>]*ng-server-context/);
    await expect(page.locator('.hud-user__name')).toHaveText(META.admin.displayName);
    await page.waitForLoadState('networkidle');
    // Only what the mock API leaves out (answers it has no data for, the SignalR hub); no hydration
    // mismatch (NG05xx) or other error
    expect(errors.filter(e => !/Failed to load resource|negotiation|Failed to start the connection/.test(e))).toEqual([]);
  });
}

test('a visitor gets no signed-in page, and nothing private', async ({ request }) => {
  const response = await request.get(SITE + '/usermanagement');

  expect(response.headers()['cache-control']).toBe('no-cache');
  const html = await response.text();
  expect(headerName(html)).toBeNull();
  expect(html).not.toContain('MasterChief117');
});

test('the server passes /api on to the backend, without its prefix', async ({ request }) => {
  const response = await request.get(SITE + '/api/seasons/current');
  expect(response.status()).toBe(200);
  expect(await response.json()).toBe(12);
});

test('another host name gets the page that renders in the browser', async ({ request }) => {
  // As a probe on the pod's address does
  const response = await request.get(`http://127.0.0.1:${process.env.E2E_PORT ?? 4300}/season/12`);
  expect(response.status()).toBe(200);
  const html = await response.text();
  expect(html).toContain('boot-shell');
  expect(html).not.toMatch(/<app-root[^>]*ng-server-context/);
});

test('the build\'s files are compressed and kept for good; the page is checked on every visit', async ({ request }) => {
  const page = await request.get(SITE + '/', { headers: { 'Accept-Encoding': 'gzip' } });
  expect(page.headers()['cache-control']).toBe('no-cache');
  expect(page.headers()['content-encoding']).toBe('gzip');
  // Loaded once the page has painted (src/app/core/server/afterFirstPaint.ts): named in the inline loader, not a <script src>
  const html = await page.text();
  expect(html).not.toMatch(/<script src="[^"]+" type="module">|rel="modulepreload"/);
  const script = /import\(new URL\("(main-[A-Za-z0-9_-]{8}\.js)"/.exec(html)![1];

  const main = await request.get(`${SITE}/${script}`, { headers: { 'Accept-Encoding': 'gzip' } });
  expect(main.headers()['cache-control']).toBe('public, max-age=31536000, immutable');
  expect(main.headers()['content-encoding']).toBe('gzip');
});

// Sign up is offered only while a season's signups are open, the same in the page the server sends
// and once the browser has taken it over: the Winter Campaign (13) has open signups in the mock
// API, the Autumn Brawl (12) none.
for (const [seasonID, offered] of [[13, true], [12, false]] as const) {
  test(`/season/${seasonID} ${offered ? 'offers' : 'does not offer'} Sign up, on the server and in the browser`, async ({ page, request }) => {
    const html = await (await request.get(SITE + '/season/' + seasonID)).text();
    expect(/>\s*Sign up\s*</.test(html)).toBe(offered);

    const { errors } = await watch(page);
    await page.goto(SITE + '/season/' + seasonID);
    await page.waitForLoadState('networkidle');
    await expect(page.locator('.season-head').getByRole('link', { name: 'Sign up' })).toHaveCount(offered ? 1 : 0);
    expect(errors.filter(e => /NG0\d|hydration/i.test(e))).toEqual([]);
  });
}

// The nav has no Login link; a visitor on a phone signs in from the header's Login button, one tap.
test('a visitor on a phone reaches the login page in one tap from the header', async ({ browser }) => {
  const context = await browser.newContext({ viewport: { width: 360, height: 640 } });
  const page = await context.newPage();
  const { errors } = await watch(page);
  await page.goto(SITE + '/');
  await expect(page.locator('.toolbar-links a.nav-link', { hasText: 'Login' })).toHaveCount(0);
  const login = page.locator('header').getByRole('link', { name: 'Login icon' });
  await expect(login).toBeVisible();
  await expect(login).toBeInViewport();
  await login.click();
  await expect(page).toHaveURL(SITE + '/login');
  await expect(page.locator('.login-panel input[name="username"]')).toBeVisible();
  expect(errors.filter(e => /NG0\d|hydration/i.test(e))).toEqual([]);
  await context.close();
});

// The own profile on a phone: Your Spartan and the settings (theme editor, tokens, identity) are below the first screen.
// The server renders them, and their code loads and runs when they are scrolled to (hydrate on viewport), so the page's
// first load on a phone doesn't wait on it. A tap there before their code is in is kept and replayed.
test.describe('the own profile on a phone', () => {
  test.use({ viewport: { width: 412, height: 823 }, isMobile: true, hasTouch: true });

  test('loads the settings\' code when they are scrolled to, not with the page', async ({ page }) => {
    await signIn(page.context(), 'admin');
    const { errors } = await watch(page);
    const scripts: string[] = [];
    page.on('request', request => {
      if (request.resourceType() === 'script')
        scripts.push(new URL(request.url()).pathname);
    });

    await page.goto(SITE + '/profile/999');
    await expect(page.locator('h1#profile-name')).toHaveText('CommanderGrif');
    // The server rendered them, out of view
    await expect(page.locator('app-theme .theme-presets button').first()).toBeAttached();
    await expect(page.locator('app-profile-spartan')).not.toBeInViewport();
    await page.waitForLoadState('networkidle');
    const loaded = scripts.length;

    await page.locator('app-theme').scrollIntoViewIfNeeded();

    await expect.poll(() => scripts.length, { message: 'the settings\' code, once they are in view' }).toBeGreaterThan(loaded);
    expect(errors.filter(e => /NG0\d|hydration/i.test(e))).toEqual([]);
  });

  test('keeps a tap on a theme made before the settings\' code is in', async ({ page }) => {
    await signIn(page.context(), 'admin');
    const { errors } = await watch(page);
    await page.goto(SITE + '/profile/999');
    await page.waitForLoadState('networkidle');
    const theme = page.locator('app-theme .theme-presets button').nth(1);
    await expect(theme).not.toHaveClass(/hud-tab--active/);

    // Scrolls it into view and taps it at once: the tap comes before the code it needs
    await theme.tap();

    await expect(theme).toHaveClass(/hud-tab--active/);
    expect(errors.filter(e => /NG0\d|hydration/i.test(e))).toEqual([]);
  });
});
