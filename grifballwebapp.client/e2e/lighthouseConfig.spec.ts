import { readFileSync } from 'node:fs';
import { createRequire } from 'node:module';
import { join } from 'node:path';
import { expect, test } from '@playwright/test';

// Lighthouse (lighthouserc.cjs, run by .github/workflows/lighthouse.yml) audits only pages the site has
// (src/app/app.routes.ts), besides its page for an unknown address: a page it lists that the site no longer has (as
// /theme was, once the theme editor moved to the profile page) answers 404 and fails the audit, signed in or out.

// Playwright runs the specs as CommonJS (no import.meta), from the client's folder, as apiOperations.mts reads it
const requireCjs = createRequire(join(process.cwd(), 'package.json'));

/** lighthouserc.cjs as a session loads it (it reads LIGHTHOUSE_SESSION when loaded): its pages as paths, and its 404 page. */
function audited(session: 'signed-in' | 'signed-out'): { pages: string[], notFoundPage: string } {
  const config = requireCjs.resolve('./lighthouserc.cjs');
  const before = process.env.LIGHTHOUSE_SESSION;
  process.env.LIGHTHOUSE_SESSION = session;
  try {
    delete requireCjs.cache[config];
    const { pages, notFoundPage } = requireCjs(config) as { pages: string[], notFoundPage: string };
    return { pages: pages.map(url => new URL(url).pathname), notFoundPage };
  } finally {
    delete requireCjs.cache[config];
    if (before === undefined)
      delete process.env.LIGHTHOUSE_SESSION;
    else
      process.env.LIGHTHOUSE_SESSION = before;
  }
}

/** The routes' paths in src/app/app.routes.ts ('season/:seasonID'), but the catch-all. */
const routes = [...readFileSync(join(process.cwd(), 'src/app/app.routes.ts'), 'utf8').matchAll(/\bpath:\s*'([^']*)'/g)]
  .map(m => m[1])
  .filter(path => path !== '**');

/** Whether a route's path ('season/:seasonID') matches a page's ('/season/12'). */
function matches(route: string, page: string): boolean {
  const want = route.split('/').filter(Boolean);
  const got = page.split('/').filter(Boolean);
  return want.length === got.length && want.every((segment, i) => segment.startsWith(':') || segment === decodeURIComponent(got[i]));
}

test('reads the routes of app.routes.ts', () => {
  expect(routes).toContain('');
  expect(routes).toContain('season/:seasonID/team/:teamID');
  expect(matches('season/:seasonID/team/:teamID', '/season/12/team/1')).toBe(true);
  expect(matches('season/:seasonID', '/season/12/team/1')).toBe(false);
});

for (const session of ['signed-out', 'signed-in'] as const) {
  test(`Lighthouse audits only pages the site has, ${session}`, () => {
    const { pages, notFoundPage } = audited(session);
    expect(pages.length).toBeGreaterThan(20);
    expect(pages.filter(page => page !== notFoundPage && !routes.some(route => matches(route, page)))).toEqual([]);
  });
}
