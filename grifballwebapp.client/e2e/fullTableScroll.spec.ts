import { expect, test, type Page } from '@playwright/test';
import { mockResponse, signIn } from './mockApi.mts';

// A card's "Full table" link opens the season page at its player stats. The sections above them (standings, this week)
// fill in after the first scroll and push the table down: the page has to end on the table, though it scrolls inside
// the side nav's content, not the body. The backend is mocked (e2e/mockApi.mts), with the standings late (season 5, the backfilled season with stats).

async function mockBackend(page: Page, standingsDelayMs: number): Promise<void> {
  await signIn(page.context(), 'player');
  await page.route(url => url.hostname !== '127.0.0.1', route => route.abort());
  await page.route('**/hub/**', route => route.fulfill({ status: 404, body: '' }));
  await page.route('**/api/**', async route => {
    const url = new URL(route.request().url());
    if (url.pathname === '/api/seasons/5/standings')
      await new Promise(resolve => setTimeout(resolve, standingsDelayMs));
    const mocked = mockResponse('player', url.pathname, url.search);
    await route.fulfill(mocked ? { status: mocked.status, contentType: mocked.contentType, body: mocked.body } : { status: 404, body: '' });
  });
}

test('Full table ends on the player stats after the standings above them load late', async ({ page }) => {
  await page.setViewportSize({ width: 1280, height: 720 });
  await mockBackend(page, 1500);
  await page.goto('/season/5/leaderboards');
  await page.getByRole('link', { name: 'Full table for Goals', exact: true }).click();
  await expect(page).toHaveURL(/rankBy=goals/);

  // The standings are in (they push the table down), and the page is back on the table
  await expect(page.locator('.season-overview__standings')).toContainText('Relentless');
  await expect(page.locator('#season-players')).toBeInViewport();
});
