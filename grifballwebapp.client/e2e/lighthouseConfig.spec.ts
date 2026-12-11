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

type Matrix = { matchingUrlPattern: string, assertions: Record<string, [string, { minScore: number }]> }[];

/** Runs `run` with these environment variables set, and restores them after. */
function withEnv<T>(names: Record<string, string>, run: () => T): T {
  const before = Object.fromEntries(Object.keys(names).map(name => [name, process.env[name]]));
  Object.assign(process.env, names);
  try {
    return run();
  } finally {
    for (const [name, value] of Object.entries(before)) {
      if (value === undefined)
        delete process.env[name];
      else
        process.env[name] = value;
    }
  }
}

/** What lighthouserc.cjs asserts as lhci assert reads assertMatrix (every entry whose pattern matches a page counts), for a session, preset and shard. */
function floors(session: 'signed-in' | 'signed-out', preset: 'mobile' | 'desktop', shard = '1/1'): { pages: string[], floorOf: (page: string, category: string) => number[] } {
  const config = requireCjs.resolve('./lighthouserc.cjs');
  return withEnv({ LIGHTHOUSE_SESSION: session, LIGHTHOUSE_PRESET: preset, LIGHTHOUSE_SHARD: shard }, () => {
    try {
      delete requireCjs.cache[config];
      const loaded = requireCjs(config) as { pages: string[], ci: { assert: { assertMatrix: Matrix } } };
      const matrix = loaded.ci.assert.assertMatrix;
      return {
        pages: loaded.pages.map(url => new URL(url).pathname),
        floorOf: (page, category) => matrix
          .filter(entry => new RegExp(entry.matchingUrlPattern).test(new URL(page, 'http://localhost:4300').href))
          .map(entry => entry.assertions[`categories:${category}`][1].minScore),
      };
    } finally {
      delete requireCjs.cache[config];
    }
  });
}

/** The performance floor a page is meant to have. */
function performanceFloor(session: string, preset: string, page: string): number {
  if (preset === 'desktop')
    return 0.98;
  return session === 'signed-in' && page === '/profile/999' ? 0.7 : 0.8;
}

test('performance is 0.8 on mobile (0.7 for the signed-in profile only) and 0.98 on desktop; the rest is 1; no page is exempt', () => {
  for (const session of ['signed-out', 'signed-in'] as const) {
    for (const preset of ['mobile', 'desktop'] as const) {
      const { pages, floorOf } = floors(session, preset);
      expect(pages.length).toBeGreaterThan(20);
      for (const page of pages) {
        // One entry of the matrix for each page and category: none is left out of any target
        for (const category of ['accessibility', 'best-practices', 'seo'])
          expect(floorOf(page, category), `${session} ${preset} ${page} ${category}`).toEqual([1]);
        expect(floorOf(page, 'performance'), `${session} ${preset} ${page} performance`).toEqual([performanceFloor(session, preset, page)]);
      }
    }
  }
});

test('the profile with the lower mobile floor is audited by one signed-in shard, and no other page matches its pattern', () => {
  const shards = [1, 2, 3, 4, 5].map(shard => floors('signed-in', 'mobile', `${shard}/5`).pages);
  expect(shards.filter(pages => pages.includes('/profile/999'))).toHaveLength(1);
  const { floorOf } = floors('signed-in', 'mobile');
  expect(floorOf('/profile/9990', 'performance')).toEqual([0.8]);
  expect(floorOf('/profile/99', 'performance')).toEqual([0.8]);
  expect(floorOf('/profile/999', 'performance')).toEqual([0.7]);
});
