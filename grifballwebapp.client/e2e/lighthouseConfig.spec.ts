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

type Assertions = Record<string, [string, { minScore: number, aggregationMethod: string }]>;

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

/** What lighthouserc.cjs asserts for a session and preset: its pages, its targets, and any per-page targets (assertMatrix). */
function targets(session: 'signed-in' | 'signed-out', preset: 'mobile' | 'desktop'): { pages: string[], assertions: Assertions, assertMatrix: unknown } {
  const config = requireCjs.resolve('./lighthouserc.cjs');
  return withEnv({ LIGHTHOUSE_SESSION: session, LIGHTHOUSE_PRESET: preset, LIGHTHOUSE_SHARD: '1/1' }, () => {
    try {
      delete requireCjs.cache[config];
      const loaded = requireCjs(config) as { pages: string[], ci: { assert: { assertions: Assertions, assertMatrix?: unknown } } };
      return { pages: loaded.pages.map(url => new URL(url).pathname), assertions: loaded.ci.assert.assertions, assertMatrix: loaded.ci.assert.assertMatrix };
    } finally {
      delete requireCjs.cache[config];
    }
  });
}

// One set of targets for every page, signed in and out (the signed-in profile's lower mobile floor is gone): no page
// is exempt from any of them, and none has targets of its own
test('performance is 0.8 on mobile and 0.98 on desktop, the rest 1, the same for every page', () => {
  for (const session of ['signed-out', 'signed-in'] as const) {
    for (const preset of ['mobile', 'desktop'] as const) {
      const { pages, assertions, assertMatrix } = targets(session, preset);
      expect(pages.length).toBeGreaterThan(20);
      expect(assertMatrix, `${session} ${preset}`).toBeUndefined();
      expect(Object.keys(assertions).sort()).toEqual(['categories:accessibility', 'categories:best-practices', 'categories:performance', 'categories:seo']);
      for (const category of ['accessibility', 'best-practices', 'seo'])
        expect(assertions[`categories:${category}`][1].minScore, `${session} ${preset} ${category}`).toBe(1);
      expect(assertions['categories:performance'][1].minScore, `${session} ${preset} performance`).toBe(preset === 'desktop' ? 0.98 : 0.8);
      // Errors, on the median of a page's runs
      for (const [level, { aggregationMethod }] of Object.values(assertions))
        expect([level, aggregationMethod]).toEqual(['error', 'median-run']);
    }
  }
});
