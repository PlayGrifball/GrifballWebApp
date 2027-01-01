import { expect, test, type Page } from '@playwright/test';
import { typed } from './mockApi.mts';

// End-to-end linking of an external login from the profile page (/profile/:userID).
//
// The backend is mocked with page.route. The provider round trip is simulated:
// the full-page navigation to /api/external-logins/link answers with the redirect the
// real server ends in (provider -> /signin-discord -> /profile/:id?linkCallback=true).

const USER_ID = 21;

interface Login { loginProvider: string; providerKey: string; providerDisplayName: string; isMain: boolean; canBeMain: boolean }
interface Call { method: string; path: string; search: string; body: unknown }

async function openProfile(page: Page, start: { hasPassword: boolean; logins: Login[] }): Promise<Call[]> {
  const state = { ...start, logins: [...start.logins] };
  const calls: Call[] = [];

  await page.route(url => url.hostname !== '127.0.0.1', route => route.abort());
  await page.route('**/hub/**', route => route.fulfill({ status: 404, body: '' }));

  await page.route('**/api/**', async route => {
    const request = route.request();
    const url = new URL(request.url());
    const path = url.pathname;
    const json = (body: unknown) => route.fulfill({ status: 200, contentType: 'application/json', body: JSON.stringify(body) });
    calls.push({ method: request.method(), path, search: url.search, body: request.postData() ? request.postDataJSON() : null });

    // Signed in (the session cookie the browser would have)
    if (path === '/api/identity/me')
      return json(typed('me', { isSysAdmin: false, isCommissioner: false, isWriter: false, isPlayer: true, displayName: 'E2E Player', userID: USER_ID }));
    if (path === '/api/identity/antiforgery-token') return json(typed('antiforgery', { token: 'e2e-xsrf' }));
    // As the API: every change from a cookie session carries the antiforgery token
    if (request.method() !== 'GET' && request.headers()['x-xsrf-token'] !== 'e2e-xsrf')
      return route.fulfill({ status: 400, headers: { 'X-Antiforgery-Rejected': 'true' }, body: '' });
    if (path === `/api/users/${USER_ID}/gamertag`) return json(typed('getGamertag', { gamertag: 'Sgt Grif' }));
    if (path === `/api/users/${USER_ID}/stats`) return json(typed('getProfileStats', { userID: USER_ID, xboxUserID: null, gamertag: 'Sgt Grif', displayName: 'Sgt Grif', isDummyUser: false, regionID: null, regionName: null, profilePicture: 'Emblem', pastGamertags: [], championships: [], awards: [], careerByGame: [], overallCareer: null, seasons: [], lateLeague: [], serviceRecord: null }));
    if (path === '/api/me/external-logins' && request.method() === 'GET')
      return json(typed('getMyExternalLogins', { ...state, providers: [{ name: 'Discord', displayName: 'Discord' }] }));
    if (path === '/api/me/external-logins/link-token') return json(typed('startExternalLoginLink', { token: 'signed-token' }));
    if (path === '/api/external-logins/link')
      return route.fulfill({ status: 302, headers: { location: `/profile/${USER_ID}?linkCallback=true` } });
    if (path === '/api/me/external-logins') {
      const login = { loginProvider: 'Discord', providerKey: '555', providerDisplayName: 'Discord', isMain: false, canBeMain: false };
      state.logins.push(login);
      return json(typed('externalLoginLinkCallback', login));
    }
    if (path === '/api/me/external-logins/remove') {
      const body = request.postDataJSON() as { providerKey: string };
      state.logins = state.logins.filter(l => l.providerKey !== body.providerKey);
      return route.fulfill({ status: 204, body: '' });
    }
    return route.fulfill({ status: 404, body: '' });
  });

  await page.goto(`/profile/${USER_ID}`);
  await expect(page.locator('h1')).toHaveText('Sgt Grif');
  await expect(page.getByRole('heading', { name: 'Linked accounts' })).toBeVisible();
  return calls;
}

test('links Discord to the signed-in account through the provider round trip', async ({ page }) => {
  const calls = await openProfile(page, { hasPassword: true, logins: [] });
  await expect(page.getByText('No linked accounts.')).toBeVisible();

  await page.getByRole('button', { name: 'Link Discord' }).click();

  await expect(page.getByRole('status')).toHaveText('Linked Discord');
  await expect(page.locator('.linked-key')).toHaveText('555');
  // The callback query parameter is gone, so a reload does not try to link again.
  await expect(page).toHaveURL(new RegExp(`/profile/${USER_ID}$`));

  const link = calls.find(c => c.path === '/api/external-logins/link');
  expect(link?.search).toBe('?provider=Discord&token=signed-token');
  // The linking itself: one POST (the GETs of the same path read the account's logins)
  expect(calls.filter(c => c.path === '/api/me/external-logins' && c.method === 'POST')).toHaveLength(1);
});

test('unlinks a login while a password remains', async ({ page }) => {
  const discord = { loginProvider: 'Discord', providerKey: '111', providerDisplayName: 'Discord', isMain: false, canBeMain: false };
  await openProfile(page, { hasPassword: true, logins: [discord] });

  await page.getByRole('button', { name: 'Unlink' }).click();
  await expect(page.getByRole('status')).toHaveText('Unlinked Discord');
  await expect(page.getByText('No linked accounts.')).toBeVisible();
});

test('does not offer to unlink the only way to sign in', async ({ page }) => {
  const discord = { loginProvider: 'Discord', providerKey: '111', providerDisplayName: 'Discord', isMain: false, canBeMain: false };
  await openProfile(page, { hasPassword: false, logins: [discord] });

  await expect(page.locator('.linked-key')).toHaveText('111');
  await expect(page.getByRole('button', { name: 'Unlink' })).toHaveCount(0);
  await expect(page.getByText('This is the only way to sign in')).toBeVisible();
});
