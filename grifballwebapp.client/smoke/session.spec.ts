import type { BrowserContext, Page } from '@playwright/test';
import { Api } from './api';
import { expect, headerName, hydrated, login, secondBrowser, test, withoutScripts } from './fixtures';
import { createLeague, newUser, smokeTag, type League } from './league';

// The cookie session and the pages the server renders for it, on the real server: the session
// cookie, logging out, a visitor's and a signed-in user's page as the server sends them, two users
// side by side, antiforgery, the theme editor, and the possible matches a visitor sees.

const SESSION_COOKIE = '__Host-Grifball';

const sessionCookie = async (context: BrowserContext) =>
  (await context.cookies()).find(c => c.name === SESSION_COOKIE);

/**
 * Signs the page in as a new user of the test's own, for a test that signs out. Signing out ends every session the
 * user has (the server changes their security stamp), so as a smoke user it would also end the sessions of the tests
 * running beside this one, whose next hub connection is then refused with "Your session has ended".
 */
async function loginAsThrowaway(page: Page, baseUrl: string, admin: Api): Promise<void> {
  const { credentials, api } = await newUser(baseUrl, admin, `smoke-${smokeTag()}-out`);
  await api.dispose();
  await login(page, credentials);
}

/** What the app shows as this user's name (no display name: the user name). */
async function shownName(admin: Api, userID: number): Promise<string> {
  const user = await admin.get('getUser', `users/${userID}`);
  return user.displayName || user.userName;
}

test.describe('session', () => {
  let league: League;
  let seasonMatchID: number;

  test.beforeAll(async ({ baseUrl, admin }) => {
    // Two teams, one match between them
    league = await createLeague(baseUrl, admin, 'session', { players: 2, captains: 2 });
    await admin.post('createSeasonMatches', `seasons/${league.seasonID}/matches/generate?homeMatchesPerTeam=1&bestOf=1`);
    const matches = await admin.get('getUnscheduledMatches', `seasons/${league.seasonID}/matches/unscheduled`);
    expect(matches.length).toBeGreaterThan(0);
    seasonMatchID = matches[0].seasonMatchID;
  });
  test.afterAll(async () => league?.close());

  test('signing in sets an HttpOnly, Secure session cookie; logging out clears it', async ({ page, baseUrl, admin, consoleErrors: _watching }) => {
    await loginAsThrowaway(page, baseUrl, admin);
    const cookie = await sessionCookie(page.context());
    expect(cookie, 'the session cookie').toBeDefined();
    expect(cookie!.httpOnly).toBe(true);
    expect(cookie!.secure).toBe(true);
    expect((await page.request.get('/api/identity/me')).status()).toBe(200);

    await page.goto('/login');
    await hydrated(page);
    const loggedOut = page.waitForResponse(r => /\/api\/identity\/logout/i.test(r.url()));
    await page.getByRole('button', { name: 'Logout' }).click();
    expect((await loggedOut).ok()).toBe(true);

    await expect.poll(() => sessionCookie(page.context())).toBeUndefined();
    expect((await page.request.get('/api/identity/me')).status()).toBe(204);
  });

  test('logging out from the user chip\'s menu ends the session and goes home', async ({ page, baseUrl, admin, consoleErrors: _watching }) => {
    await loginAsThrowaway(page, baseUrl, admin);
    await page.goto(`/season/${league.seasonID}`);
    const chip = page.locator('button.hud-user');
    await chip.click();
    await expect(chip).toHaveAttribute('aria-expanded', 'true');
    await expect(page.getByRole('menuitem', { name: 'Profile' })).toBeFocused();

    const loggedOut = page.waitForResponse(r => /\/api\/identity\/logout/i.test(r.url()));
    await page.getByRole('menuitem', { name: 'Log out' }).click();
    expect((await loggedOut).ok()).toBe(true);

    await expect(page).toHaveURL(/\/$/);
    await expect(page.locator('.hud-user')).toHaveCount(0);
    await expect(page.locator('header').getByRole('link', { name: 'Login icon' })).toBeVisible();
    await expect.poll(() => sessionCookie(page.context())).toBeUndefined();
    expect((await page.request.get('/api/identity/me')).status()).toBe(204);
  });

  test('a visitor gets the page with its content in the HTML', async ({ playwright, baseUrl }) => {
    // A plain request: no browser, no cookie
    const http = await playwright.request.newContext({ baseURL: baseUrl });
    try {
      const response = await http.get(`/season/${league.seasonID}`);
      expect(response.status()).toBe(200);
      const html = withoutScripts(await response.text());
      expect(html).toContain(league.name);
      expect(headerName(html)).toBeNull();
      expect(response.headers()['cache-control']).not.toMatch(/private/);
    } finally {
      await http.dispose();
    }
  });

  test('a signed-in user gets their own page, rendered with their name and kept private', async ({ page, smoke, admin, playwright, baseUrl, consoleErrors: _watching }) => {
    await login(page, smoke[0]);
    const cookie = await sessionCookie(page.context());
    const name = await shownName(admin, admin.userID);

    const http = await playwright.request.newContext({ baseURL: baseUrl });
    try {
      const response = await http.get(`/season/${league.seasonID}`, { headers: { Cookie: `${SESSION_COOKIE}=${cookie!.value}` } });
      expect(response.status()).toBe(200);
      const html = withoutScripts(await response.text());
      expect(headerName(html)).toBe(name);
      expect(html).toContain(league.name);
      expect(response.headers()['cache-control']).toBe('private, no-store');
    } finally {
      await http.dispose();
    }
  });

  test('two users side by side each see only their own name, also after a reload', async ({ page, smoke, browser, baseUrl, admin, consoleErrors: _watching }) => {
    const second = await Api.login(baseUrl, smoke[1]);
    const names = [await shownName(admin, admin.userID), await shownName(admin, second.userID)];
    await second.dispose();
    expect(names[0]).not.toBe(names[1]);

    await login(page, smoke[0]);
    const other = await secondBrowser(browser, smoke[1]);
    try {
      const pages = [page, other.page];
      for (const path of ['/', `/season/${league.seasonID}`, `/seasonmatch/${seasonMatchID}`]) {
        for (const reload of [false, true]) {
          for (const [i, p] of pages.entries()) {
            if (reload)
              await p.reload();
            else
              await p.goto(path);
            await expect(p.locator('.hud-user__name'), `${path} for user ${i + 1}`).toHaveText(names[i]);
          }
        }
        // As the server drew it for each of them, side by side
        for (const [i, p] of pages.entries()) {
          const response = await p.request.get(path);
          expect(headerName(withoutScripts(await response.text())), `${path} drawn for user ${i + 1}`).toBe(names[i]);
        }
      }
      expect(other.consoleErrors.unexpected()).toEqual([]);
    } finally {
      await other.context.close();
    }
  });

  test('a commissioner\'s change carries the antiforgery token; without it the same request is refused and changes nothing', async ({ adminPage: page, admin, baseUrl }) => {
    const { user, api } = await newUser(baseUrl, admin, `smoke-${smokeTag()}-xsrf`);
    await api.dispose();

    await page.goto(`/usermanagement/edituser/${user.userID}`);
    await expect(page.locator('input[name="userName"]')).toHaveValue(user.userName);
    await hydrated(page);
    const displayName = `${user.userName} ok`;
    await page.locator('input[name="displayName"]').fill(displayName);
    const sent = page.waitForRequest(r => /\/api\/users\/\d+$/i.test(r.url()) && r.method() === 'POST');
    await page.getByRole('button', { name: 'Update User' }).click();
    const request = await sent;
    expect((await request.allHeaders())['x-xsrf-token'], 'X-XSRF-TOKEN').toBeTruthy();
    expect((await request.response())?.status()).toBe(204);
    const saved = await admin.get('getUser', `users/${user.userID}`);
    expect(saved.displayName).toBe(displayName);

    // The same change with the browser's cookies (session and antiforgery) but no token
    const forged = await page.request.post(`/api/users/${user.userID}`, { data: { ...saved, displayName: `${user.userName} bad` } });
    expect([400, 403]).toContain(forged.status());
    const after = await admin.get('getUser', `users/${user.userID}`);
    expect(after.displayName).toBe(displayName);
  });

  test('the profile\'s theme editor shows the account\'s theme, applies a color, and "Reset to Archive Vault" puts the default back', async ({ page, admin, baseUrl, consoleErrors: _watching }) => {
    const variable = (name: string) => page.evaluate(n => getComputedStyle(document.documentElement).getPropertyValue(n).trim().toLowerCase(), name);
    // On a phone
    await page.setViewportSize({ width: 360, height: 640 });
    await page.goto('/');
    await expect.poll(() => variable('--primary')).not.toBe('');
    const defaults = { seed: await variable('--primary'), shade: await variable('--primary-40') };

    // A user of the test's own: the editor saves what it is given to the account
    const { credentials, user, api } = await newUser(baseUrl, admin, `smoke-${smokeTag()}-theme`);
    try {
      const noneSaved = page.waitForResponse(r => /\/api\/me\/theme$/i.test(r.url()));
      await login(page, credentials);
      await noneSaved;
      // A theme saved from another device: once it shows, the editor has what the account has, and won't replace
      // what is typed next
      await api.post('setMyTheme', 'me/theme', {
        era: '', font: 'Rajdhani', primary: '#3366ff', secondary: '#2C3344', tertiary: '#E6C15A',
        neutral: '#6B768F', neutralVariant: '#5C667D', error: '#E5484D',
      });
    } finally {
      await api.dispose();
    }
    await page.goto(`/profile/${user.userID}`);
    const picker = page.locator('app-theme app-palette').first().locator('input');
    await expect(picker).toBeVisible();
    await expect.poll(() => variable('--primary')).toBe('#3366ff');

    await picker.fill('#ff3366');
    await picker.press('Enter');
    await expect.poll(() => variable('--primary')).toBe('#ff3366');
    await expect.poll(() => variable('--primary-40')).not.toBe(defaults.shade);

    await page.getByRole('button', { name: 'Reset to Archive Vault' }).click();
    await expect.poll(() => variable('--primary')).toBe(defaults.seed);
    await expect.poll(() => variable('--primary-40')).toBe(defaults.shade);

    // Nothing wider than the phone
    expect(await page.evaluate(() => document.documentElement.scrollWidth)).toBeLessThanOrEqual(360);
  });

  test('a visitor sees the possible matches on a match page', async ({ page, playwright, baseUrl, consoleErrors: _watching }) => {
    // In the page the server sends, under way (the server never looks: it is slow)
    const http = await playwright.request.newContext({ baseURL: baseUrl });
    try {
      const html = withoutScripts(await (await http.get(`/seasonmatch/${seasonMatchID}`)).text());
      expect(html).toContain('Possible Matches');
      expect(html).toContain('Loading games for these teams');
    } finally {
      await http.dispose();
    }

    await page.goto(`/seasonmatch/${seasonMatchID}`);
    const section = page.locator('section.lobby-possibles');
    await expect(section.getByRole('heading', { name: 'Possible Matches' })).toBeVisible();
    // Then the list, none, or (previews have no Halo Infinite credentials) the search failing; never stuck
    await expect(section).not.toContainText('Loading games for these teams', { timeout: 60_000 });
    await expect(section).toContainText(/No games found for these teams yet\.|Could not look for games right now\.|: \d+ - \d+/);
    // Reporting a game is for the organizers
    await expect(section.getByRole('button', { name: 'SUBMIT' })).toHaveCount(0);
  });
});
