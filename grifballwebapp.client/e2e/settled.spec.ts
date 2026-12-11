import { expect, test } from '@playwright/test';
import { settled } from './testPages.mts';

// settled() (testPages.mts) on pages made for each case with page.setContent: no app, no mock API.
test.describe('settled()', () => {
  test('waits for a running animation to finish, and not for an endless one', async ({ page }) => {
    await page.setContent(`<style>
      @keyframes fade { from { opacity: 0; } }
      @keyframes spin { to { transform: rotate(1turn); } }
      .fade { animation: fade 400ms; }
      .spin { animation: spin 1s infinite; }
    </style><div class="spin">spinner</div><div id="box" class="fade">box</div>`);
    await settled(page);
    // A finished animation leaves getAnimations(): returned early, the fade would still be there
    expect(await page.evaluate(() => document.getElementById('box')!.getAnimations().length)).toBe(0);
  });

  test('fails past its limit, naming what still animates and on what, an SVG\'s classes included', async ({ page }) => {
    await page.setContent(`<style>
      @keyframes grow { to { r: 20px; } }
      .ring { animation: grow 60s; }
    </style><svg width="50" height="50"><circle class="ring hud" cx="25" cy="25" r="5" /></svg>`);
    await expect(settled(page, { animationsMs: 300 })).rejects.toThrow('The page did not settle in 300 ms: still animating grow on circle.ring.hud');
  });

  test('blames only what holds it up: an endless spinner going alongside is not named', async ({ page }) => {
    await page.setContent(`<style>
      @keyframes fade { from { opacity: 0; } }
      @keyframes spin { to { transform: rotate(1turn); } }
      .slow { animation: fade 60s; }
      .spinner { animation: spin 1s infinite; }
    </style><div class="spinner">spinner</div><div class="slow">box</div>`);
    const error = await settled(page, { animationsMs: 300 }).catch((caught: Error) => caught);
    expect(error).toBeInstanceOf(Error);
    expect((error as Error).message).toContain('fade on div.slow');
    expect((error as Error).message).not.toContain('spin');
  });

  test('gives any other error as it is: a page closed while it waits is not "did not settle"', async ({ page }) => {
    await page.setContent(`<style>
      @keyframes fade { from { opacity: 0; } }
      div { animation: fade 60s; }
    </style><div>box</div>`);
    const waiting = settled(page, { animationsMs: 30_000 }).catch((error: Error) => error);
    await page.waitForTimeout(200); // eslint-disable-line sonarjs/no-fixed-wait-in-tests -- settled() has to be waiting before the page goes
    await page.close();
    const error = await waiting;
    expect(error).toBeInstanceOf(Error);
    expect((error as Error).message).not.toContain('did not settle');
  });

  test('brings each chart waiting below the screen near it so it draws, then scrolls back to where the page was', async ({ page }) => {
    // Two charts as app-chart is: waiting until in view (an IntersectionObserver), then drawn. One is in a box that
    // scrolls of its own, in a page that scrolls too, as the site's content is
    await page.setContent(`<div style="height: 300vh"></div><app-chart data-chart="waiting">one</app-chart>
      <main style="height: 50vh; overflow: auto"><div style="height: 300vh"></div><app-chart data-chart="waiting">two</app-chart>
        <div style="height: 300vh"></div></main><div style="height: 300vh"></div>
      <script>
        for (const chart of document.querySelectorAll('app-chart')) {
          const near = new IntersectionObserver(entries => {
            if (!entries.some(entry => entry.isIntersecting)) return;
            near.disconnect();
            chart.dataset.chart = 'drawn';
          });
          near.observe(chart);
        }
      </script>`);
    await page.evaluate(() => { scrollTo(0, 100); document.querySelector('main')!.scrollTop = 50; });
    await settled(page);
    expect(await page.evaluate(() => [...document.querySelectorAll<HTMLElement>('app-chart')].map(chart => chart.dataset['chart']))).toEqual(['drawn', 'drawn']);
    expect(await page.evaluate(() => [scrollY, document.querySelector('main')!.scrollTop])).toEqual([100, 50]);
  });

  test('brings near the screen a chart that appears below it while it waits, as one after its data loads', async ({ page }) => {
    // A fade holds settled() up for a second; the chart comes in half-way through it, after the first look for charts
    await page.setContent(`<style>
        @keyframes fade { from { opacity: 0; } }
        .fade { animation: fade 1s; }
      </style><div class="fade">rows</div><div style="height: 300vh"></div><div id="later"></div><div style="height: 300vh"></div>
      <script>
        setTimeout(() => {
          const chart = document.createElement('app-chart');
          chart.dataset.chart = 'waiting';
          chart.textContent = 'late';
          document.getElementById('later').appendChild(chart);
          const near = new IntersectionObserver(entries => {
            if (!entries.some(entry => entry.isIntersecting)) return;
            near.disconnect();
            chart.dataset.chart = 'drawn';
          });
          near.observe(chart);
        }, 500);
      </script>`);
    await page.evaluate(() => scrollTo(0, 100));
    await settled(page, { animationsMs: 3000 });
    expect(await page.evaluate(() => document.querySelector<HTMLElement>('app-chart')?.dataset['chart'])).toBe('drawn');
    expect(await page.evaluate(() => scrollY)).toBe(100);
  });

  test('fails naming a chart that never draws', async ({ page }) => {
    await page.setContent(`<app-chart data-chart="waiting" aria-label="Goals by night" style="display: none"></app-chart>`);
    await expect(settled(page, { animationsMs: 300 })).rejects.toThrow('The page did not settle in 300 ms: still drawing Goals by night');
  });

  test('waits for the header to stop moving: the frames after its last change, not before', async ({ page }) => {
    // The header's link changes width on each of its first 30 frames, as the toolbar measuring itself again
    await page.setContent(`<header class="hud-header"><a id="link" style="display: inline-block; width: 10px;">x</a></header>
      <script>
        window.moves = 0;
        const move = () => {
          document.getElementById('link').style.width = (10 + ++window.moves) + 'px';
          if (window.moves < 30) requestAnimationFrame(move);
        };
        requestAnimationFrame(move);
      </script>`);
    await settled(page);
    expect(await page.evaluate(() => (window as unknown as { moves: number }).moves)).toBe(30);
  });

  test('fails when the header keeps moving, saying so', async ({ page }) => {
    await page.setContent(`<header class="hud-header"><a id="link" style="display: inline-block; width: 10px;">x</a></header>
      <script>
        let width = 10;
        const move = () => {
          document.getElementById('link').style.width = (10 + (++width % 20)) + 'px';
          requestAnimationFrame(move);
        };
        requestAnimationFrame(move);
      </script>`);
    await expect(settled(page, { layoutFrames: 30 })).rejects.toThrow('The header was still moving after 30 frames');
  });
});
