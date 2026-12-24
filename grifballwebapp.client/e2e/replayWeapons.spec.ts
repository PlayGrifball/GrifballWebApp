import { expect, test, type Page } from '@playwright/test';
import { forgetGlDraws, readGl, recordGl } from './glRecorder.mts';
import { mockResponse, typed } from './mockApi.mts';
import { spartanIndices, syntheticBall, syntheticSpartan } from './syntheticCourt.mts';
import type { MatchDetailsDto } from '../src/generated/api/models';

// Everyone who lives holds something in Grifball: the hammer, the sword or the ball. Here the replay is played in a
// browser with a made-up Spartan for every player, each one's parts of a size of their own, so that WebGL's own draws say
// who holds what.

const matchID = '0f8fad5b-d9cb-469f-a165-70867728950e';
const everyone = [0, 1, 2, 3, 4, 5, 6, 7];
const rate = 60, start = 600;

// The software renderer, by name: a runner has no GPU, and Chromium no longer falls back to it unasked
test.use({
  launchOptions: {
    args: ['--use-angle=swiftshader', '--enable-unsafe-swiftshader', '--ignore-gpu-blocklist'],
    ...(process.env.PW_CHROMIUM_PATH ? { executablePath: process.env.PW_CHROMIUM_PATH } : {}),
  },
});

/** Opens the mock's match in the theater, on the plain court, every player with a Spartan. The film names a rifle for half of them and nothing for the rest, until each has a hammer at 50 s; player 3 has the sword from 42 s. */
async function openTheater(page: Page): Promise<void> {
  const details = JSON.parse(mockResponse('anon', `/api/matches/${matchID}`)!.body) as MatchDetailsDto;
  const users = details.teams.flatMap(team => team.players);
  const replay = JSON.parse(mockResponse('anon', `/api/matches/${matchID}/replay`)!.body) as { players: { xuid: string }[], weapons: object[] };
  replay.players.forEach((player, i) => { player.xuid = String(users[i].xboxUserID); });
  replay.weapons = [
    ...everyone.map(player => ({ tick: start, player, ...(player % 2 ? { weapon: 'MA40 Assault Rifle' } : {}) })),
    { tick: start + 42 * rate, player: 3, weapon: 'Energy Sword' },
    ...everyone.map(player => ({ tick: start + 50 * rate, player, weapon: 'Gravity Hammer' })),
  ];
  const model = (body: Buffer) => ({ status: 200, contentType: 'model/gltf-binary', body });
  await page.route('**/api/**', route => {
    const url = new URL(route.request().url());
    const mocked = mockResponse('anon', url.pathname, url.search);
    return mocked ? route.fulfill(mocked) : route.fallback();
  });
  await page.route(`**/api/matches/${matchID}/replay*`, route => route.fulfill({ status: 200, contentType: 'application/json', body: JSON.stringify(replay) }));
  await page.route('**/api/users/*/spartan', route => route.fulfill({ status: 200, contentType: 'application/json', body: JSON.stringify(typed('getUserSpartan', {
    choice: null, files: ['glb-lite'], hasEquippedSet: true, progress: null, queuePosition: null, renderError: null, renderState: 'Done', renderedAt: '2026-10-30T23:40:00Z', retryAt: null, weapon: null,
  })) }));
  for (const [i, user] of users.entries()) await page.route(`**/api/users/${user.userID}/spartan/glb-lite*`, route => route.fulfill(model(syntheticSpartan(i))));
  for (const path of ['**/api/spartan-animations/*', '**/api/objects/ball']) await page.route(path, route => route.fulfill(model(syntheticBall())));

  await recordGl(page);
  await page.addInitScript(() => {
    const small = new CSSStyleSheet();
    small.replaceSync('.mr-stage { width: 256px !important; min-height: 0 !important; aspect-ratio: 16 / 9 !important; } app-flipyap { display: none !important; }');
    document.adoptedStyleSheets = [...document.adoptedStyleSheets, small];
  });
  await page.goto(`/match/${matchID}`);
  await page.getByRole('heading', { name: 'Replay', exact: true }).scrollIntoViewIfNeeded();
  await page.getByRole('button', { name: 'Theater' }).click();
  await page.getByLabel(/^Theater view\./).scrollIntoViewIfNeeded();
  await expect(page.getByText('8 of 8 players shown as their Spartan')).toBeVisible({ timeout: 45_000 });
}

/** What is drawn of each player's Spartan at a moment: who shows a body, a hammer and a sword. */
async function drawnAt(page: Page, second: number): Promise<Record<'body' | 'hammer' | 'sword', number[]>> {
  await page.getByLabel('Position in the match').fill(String(second));
  // A frame of before the seek may still be on its way: what is drawn after two more is of this moment
  const frames = () => page.evaluate(async () => { for (let i = 0; i < 3; i++) await new Promise(requestAnimationFrame); });
  await frames();
  await forgetGlDraws(page);
  await expect.poll(async () => (await readGl(page, [])).programs.some(({ counts }) => counts.length > 0), { timeout: 15_000 }).toBe(true);
  await frames();
  const counts = new Set((await readGl(page, [])).programs.flatMap(program => program.counts));
  const who = (part: 'body' | 'hammer' | 'sword') => everyone.filter(player => counts.has(spartanIndices(part, player)));
  return { body: who('body'), hammer: who('hammer'), sword: who('sword') };
}

test('every living player of a replay holds the hammer, the sword or the ball, whatever the film calls it', async ({ page }) => {
  test.setTimeout(90_000);
  await openTheater(page);
  const but = (...players: number[]) => everyone.filter(player => !players.includes(player));
  // Looked at again while it is not so: as the Spartans' shaders are made the picture stands, and what is drawn then is single parts, unseen
  const shows = (second: number, wanted: Awaited<ReturnType<typeof drawnAt>>) => expect.poll(() => drawnAt(page, second), { timeout: 15_000 }).toEqual(wanted);

  // A rifle or nothing, says the film
  await shows(5, { body: everyone, hammer: everyone, sword: [] });
  // Player 2 carries the ball
  await shows(20, { body: everyone, hammer: but(2), sword: [] });
  // Player 3 has the sword out; player 5 is dead
  await shows(45, { body: but(5), hammer: but(3, 5), sword: [3] });
  await shows(55, { body: but(5), hammer: but(5), sword: [] });
});
