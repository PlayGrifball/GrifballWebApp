import { expect, test, type Locator, type Page, type TestInfo } from '@playwright/test';
import { forgetGlDraws, readGl, recordGl, readTextures, TEXTURE_LIMITS, type GlProgram, type GlRecord, type GlSamplers } from './glRecorder.mts';
import { mockResponse, typed } from './mockApi.mts';
import { indicesOf, PIECES, syntheticBall, syntheticCourt, type Piece } from './syntheticCourt.mts';
import type { MatchDetailsDto } from '../src/generated/api/models';

// The replay theater draws the map's court through many patches joined to three.js's shaders (matchReplay/shaderPatch.ts).
// The unit tests read the patched text; only a browser compiles it. Here it is: a made-up court with one piece for each
// kind of material and every part of the look switched on (syntheticCourt.mts), in a small canvas. Two faults that only
// showed in a browser, which this is here to catch: a uniform with a name GLSL ES 3.00 keeps for itself (`flat`), and two
// materials patched differently that shared one program, whose samplers then clashed.

const matchID = '0f8fad5b-d9cb-469f-a165-70867728950e';
/** The replay's floor, in meters: the lowest height of the mock's match (matchReplay in mockApi.mts), 475 feet. */
const floor = 475 * 0.3048;

/**
 * How long a test may take, and in it the court to be drawn. Only there to end one that hangs: a runner draws the court on
 * its processor, in 1 to 2 minutes by how busy it is, and a slow one is no fault of the shaders. A fault ends the wait at once.
 */
const TEST_LIMIT = 300_000;
const DRAWN_LIMIT = 180_000;

// The software renderer, by name: a runner has no GPU, and Chromium no longer falls back to it unasked
test.use({
  launchOptions: {
    args: ['--use-angle=swiftshader', '--enable-unsafe-swiftshader', '--ignore-gpu-blocklist'],
    ...(process.env.PW_CHROMIUM_PATH ? { executablePath: process.env.PW_CHROMIUM_PATH } : {}),
  },
});

/**
 * three.js's word on a program with more textures than one shader may read. It counts both shaders' together, and WebGL
 * does not: such a program is sound while each shader's own fit, which texturesFit tells.
 */
const MANY_UNITS = /WebGLTextures: Trying to use \d+ texture units while this GPU supports only/;

/** What the page complained of: the console's errors and warnings, and errors thrown. */
function complaintsOf(page: Page): string[] {
  const complaints: string[] = [];
  page.on('console', message => {
    if (message.type() === 'error' || message.type() === 'warning' && !MANY_UNITS.test(message.text())) complaints.push(`${message.type()}: ${message.text()}`);
  });
  page.on('pageerror', error => complaints.push(`thrown: ${error.message}`));
  return complaints;
}

/** Opens the mock's match with the made-up court as its map's, and its theater, in a small canvas. The court's requests. */
async function openTheater(page: Page): Promise<string[]> {
  const asked: string[] = [];
  const model = (body: Buffer) => ({ status: 200, contentType: 'model/gltf-binary', body });
  await page.route('**/api/**', route => {
    const url = new URL(route.request().url());
    const mocked = mockResponse('anon', url.pathname, url.search);
    return mocked ? route.fulfill(mocked) : route.fallback();
  });
  await page.route(`**/api/matches/${matchID}`, route => {
    const details = JSON.parse(mockResponse('anon', `/api/matches/${matchID}`)!.body) as MatchDetailsDto;
    details.replay!.hasCourtModel = true;
    return route.fulfill({ status: 200, contentType: 'application/json', body: JSON.stringify(typed('getMatchDetails', details)) });
  });
  await page.route('**/court-model*', route => {
    asked.push(route.request().url());
    return route.fulfill(model(syntheticCourt(floor)));
  });
  // Not what is tested here: no player has a Spartan, there are no clips, and the ball is a small board
  await page.route('**/api/users/*/spartan', route => route.fulfill({ status: 200, contentType: 'application/json', body: JSON.stringify(typed('getUserSpartan', {
    choice: null, files: [], hasEquippedSet: false, progress: null, queuePosition: null, renderError: null, renderState: null, renderedAt: null, retryAt: null, weapon: null,
  })) }));
  for (const path of ['**/api/spartan-animations/*', '**/api/objects/ball']) await page.route(path, route => route.fulfill(model(syntheticBall())));

  await recordGl(page);
  // Few pixels: what is tested is that they are drawn, not how they look. And no Flipyap over them
  await page.addInitScript(() => {
    const small = new CSSStyleSheet();
    small.replaceSync('.mr-stage { width: 256px !important; min-height: 0 !important; aspect-ratio: 16 / 9 !important; } app-flipyap { display: none !important; }');
    document.adoptedStyleSheets = [...document.adoptedStyleSheets, small];
  });
  await page.goto(`/match/${matchID}`);
  await page.getByRole('heading', { name: 'Replay', exact: true }).scrollIntoViewIfNeeded();
  await page.getByRole('button', { name: 'Theater' }).click();
  await theater(page).scrollIntoViewIfNeeded();
  return asked;
}
const theater = (page: Page): Locator => page.getByLabel(/^Theater view\./);

/** Whether a program reads a uniform, and it is not all 0. */
const has = (program: GlProgram, name: string): boolean => program.uniforms[name]?.some(v => v !== 0) ?? false;
const draws = (program: GlProgram, piece: Piece): boolean => program.counts.includes(indicesOf(piece));

/** The parts of the look every lit piece of the court takes, each by a uniform that is 0 until the part is on. */
const everyPiece = {
  fog: 'gameFogB', 'volumetric fog': 'gameFogVolume', 'sky light': 'gameSkyReach', 'sky light\'s color': 'gameSkyUp', 'the game\'s highlights': 'gameGrazing', 'the game\'s diffuse light': 'gameDiffuse',
  'the reflection volume': 'gameVolumeOn', 'the global cubemap': 'gameCubeReach', 'cloud shadows': 'gameCloudOn',
  'the sun\'s cascades': 'CSM_cascades', 'the map\'s point light': 'pointLights[0].color', 'the map\'s spot light': 'spotLights[0].color',
};
/** The lit pieces, those of them the contact shading leaves out (see-through, cut-out or the water), and what each has of its own. */
const litPieces: Piece[] = ['plain', 'textured', 'forgeBlock', 'glass', 'rock', 'water', 'emissive', 'cutOut', 'scoreLit', 'farRing', 'farTree', 'bed', 'blockPicture', 'blockGlow', 'blockDark', 'blockRed'];
const unshaded: Piece[] = ['glass', 'cutOut', 'water'];
const own: Partial<Record<Piece, string[]>> = {
  forgeBlock: ['cForge'], rock: ['rockOwnStrength'], water: ['gameWaterShown', 'gameWaterSeen'], emissive: ['emissive'], farRing: ['farBias'],
  // Drawn as one, each with its own numbers (gameBatches.ts)
  blockPicture: ['batchLooks'], blockGlow: ['batchLooks'], blockDark: ['batchLooks'], blockRed: ['batchLooks'],
};
/** What is drawn by a shader of its own: uniforms its program reads that are not 0, and none other's does together. */
const ownShaders: Record<string, string[]> = {
  'the sky, through the fog': ['aerosol', 'rayleighStrength', 'gameFogB'],
  'the stars, through the fog': ['emissiveTiling', 'light', 'gameFogB'],
  'the nebula, through the fog': ['strength', 'gameFogB'],
  'the display transform': ['paperWhite', 'lutScale'],
  'the bloom\'s threshold': ['threshold', 'highlight'],
  'the bloom\'s sum': ['layers', 'tint'],
  'the contact shading': ['falloff', 'limits'],
  'the temporal antialiasing': ['range', 'size'],
  'the effects\' mask': ['maskNumbers', 'maskExposure'],
  'the sharpening': ['paperWhite', 'strength'],
  'the light bridge': ['Global_Opacity', 'Emissive_Mult', 'gameFogB'],
  'the light bridge\'s beam': ['diffuse_texture1_tint', 'gameFogB'],
  'the energy stream': ['distortBy', 'tint', 'alpha'],
  'the waterfall\'s steam': ['frames', 'columns'],
  'the tower beam\'s column, through the fog': ['distortionStrength', 'axis', 'gameFogB'],
  'the tower beam\'s ball': ['fresnel', 'intensity', 'opacity'],
  'the tower beam\'s glow, through the fog': ['axis', 'fades', 'gameFogB'],
  'the tower beam\'s halo': ['redOnly', 'axis'],
};

/** What three.js's own lit shader has. */
const lit = ['roughness', 'directionalLights[0].color'];
/** The parts of the desktop's look by a uniform of each: those no phone has room for, and the game's light, which one that can carry it has. */
const heavy = ['batchLooks', 'gameAoLights', 'gameWaterShown', 'CSM_cascades', 'cForge', 'rockOwnStrength'];
const gameLight = ['gameFogB', 'gameSkyReach', 'paperWhite'];
/** The light bridge and its beam have shaders of their own in the game's light; in the plain look they are lit as three.js does it, as the rest is. */
const bridge: Piece[] = ['hardLight', 'lightBeam'];
/** What a phone draws with a shader of its own, in the game's light. */
const phoneShaders = ['the sky, through the fog', 'the display transform', 'the light bridge', 'the light bridge\'s beam'];
/** Every uniform these tests look at. */
const watched = [...new Set([...Object.values(everyPiece), 'gameAoLights', ...Object.values(own).flat(), ...Object.values(ownShaders).flat(), ...heavy, ...gameLight, ...lit])];

/** What of the look has not been drawn yet, each in words: empty once all of it is on. */
function missing({ programs }: GlRecord): string[] {
  const left: string[] = [];
  for (const piece of litPieces) {
    const wanted = [...Object.values(everyPiece), ...(unshaded.includes(piece) ? [] : ['gameAoLights']), ...(own[piece] ?? [])];
    // The program that comes nearest: a piece is drawn by others too (the shadow maps', the depth's)
    const lacks = programs.filter(program => draws(program, piece)).map(program => wanted.filter(name => !has(program, name)));
    const nearest = lacks.sort((a, b) => a.length - b.length)[0];
    if (!nearest) left.push(`${piece}: not drawn`);
    else if (nearest.length > 0) left.push(`${piece}: drawn without ${nearest.join(', ')}`);
  }
  for (const [part, uniforms] of Object.entries(ownShaders))
    if (!programs.some(program => uniforms.every(name => has(program, name)))) left.push(`${part}: not drawn`);
  return left;
}

/** The first camera's places of three pieces in the picture, as shares of its width and height. */
const spots = { floor: [0.35, 0.75], forgeBlock: [0.5, 0.5], scoreLit: [0.471, 0.225] } as const;

/** The picture's colors at those places (red, green and blue, 0 to 255), each the mean of nine pixels. */
async function colorsOf(page: Page, picture: Buffer): Promise<Record<keyof typeof spots, number[]>> {
  return page.evaluate(async ([data, places]) => {
    const image = new Image();
    image.src = `data:image/png;base64,${data}`;
    await image.decode();
    const context = new OffscreenCanvas(image.width, image.height).getContext('2d', { willReadFrequently: true })!;
    context.drawImage(image, 0, 0);
    return Object.fromEntries(Object.entries(places).map(([name, [x, y]]) => {
      const { data: pixels } = context.getImageData(Math.round(x * image.width) - 1, Math.round(y * image.height) - 1, 3, 3);
      return [name, [0, 1, 2].map(channel => pixels.filter((_, i) => i % 4 === channel).reduce((sum, v) => sum + v, 0) / 9)];
    })) as Record<keyof typeof places, number[]>;
  }, [picture.toString('base64'), spots] as const);
}

/**
 * Fails when a material's shader reads more textures than Windows and Macs let it (TEXTURE_LIMITS, a limit for each
 * shader and one for both; a texture both read counts twice there). The counts are printed whatever they are, and a
 * fragment shader with no room left is warned of.
 */
async function texturesFit(page: Page, info: TestInfo): Promise<void> {
  const { programs, faults } = await readTextures(page);
  const most = new Map<string, GlSamplers>();
  for (const program of programs) {
    const known = most.get(program.material);
    if (!known || program.fragment.length + program.vertex.length > known.fragment.length + known.vertex.length) most.set(program.material, program);
  }
  const lines = [...most.values()].sort((a, b) => b.fragment.length - a.fragment.length)
    .map(({ material, vertex, fragment }) => `${fragment.length} fragment + ${vertex.length} vertex = ${fragment.length + vertex.length}  ${material}`);
  const table = [`Textures read (at most ${TEXTURE_LIMITS.fragment} fragment, ${TEXTURE_LIMITS.vertex} vertex, ${TEXTURE_LIMITS.both} both), each material's most:`, ...lines].join('\n');
  console.log(table);
  await info.attach('textures', { body: table, contentType: 'text/plain' });

  const named = ({ material, vertex, fragment }: GlSamplers) => `${material}: ${fragment.length} in the fragment shader (${fragment.join(', ')}), ${vertex.length} in the vertex shader (${vertex.join(', ')})`;
  for (const program of most.values()) if (program.fragment.length === TEXTURE_LIMITS.fragment) console.log(`::warning title=No texture left::${named(program)}`);
  const over = programs.filter(({ vertex, fragment }) => fragment.length > TEXTURE_LIMITS.fragment || vertex.length > TEXTURE_LIMITS.vertex || fragment.length + vertex.length > TEXTURE_LIMITS.both);
  expect({ 'read more textures than a shader may': [...new Set(over.map(named))], faults }).toEqual({ 'read more textures than a shader may': [], faults: [] });
}

/** Waits until `left` names nothing more, or something is wrong already; then nothing may be: no shader, no draw, no word from the page. */
async function drawnWhole(page: Page, complaints: string[], left: (record: GlRecord) => string[], timeout: number): Promise<GlRecord> {
  let record: GlRecord = { broken: [], errors: [], programs: [] };
  await expect.poll(async () => {
    record = await readGl(page, watched);
    return record.broken.length + record.errors.length + complaints.length > 0 || left(record).length === 0;
  }, { timeout, intervals: [500] }).toBe(true).catch(() => { /* What is missing is named below */ });
  // Together: the console's word on a fault says more than the fault
  expect({ broken: record.broken, errors: record.errors, complaints }).toEqual({ broken: [], errors: [], complaints: [] });
  expect(left(record), 'parts not drawn').toEqual([]);
  return record;
}

/** The theater's picture, kept with the test's results, shows the court: its floor lit, the block on it, the scoreboard's red. */
async function showsTheCourt(page: Page, info: TestInfo): Promise<void> {
  const picture = await theater(page).screenshot();
  await info.attach('theater', { body: picture, contentType: 'image/png' });
  const { floor: ground, forgeBlock, scoreLit } = await colorsOf(page, picture);
  expect(Math.min(...ground), `the floor, ${ground}`).toBeGreaterThan(40);
  expect(Math.max(...ground.map((v, i) => Math.abs(v - forgeBlock[i]))), `the floor, ${ground}, and the block, ${forgeBlock}`).toBeGreaterThan(20);
  expect(scoreLit[0] - Math.max(scoreLit[1], scoreLit[2]), `the scoreboard, ${scoreLit}`).toBeGreaterThan(40);
}

test('every shader of the replay court builds and draws, with every part of its look on', async ({ page }, info) => {
  test.setTimeout(TEST_LIMIT);
  const complaints = complaintsOf(page);
  const asked = await openTheater(page);

  const { programs } = await drawnWhole(page, complaints, missing, DRAWN_LIMIT);
  expect(asked).toHaveLength(1);
  expect(asked[0]).not.toContain('phone');
  await showsTheCourt(page, info);
  await texturesFit(page, info);

  // The map's scoreboard: the first team's 0 at the start, its 1 at the end, the other segment not there
  expect(programs.some(program => draws(program, 'scoreDark'))).toBe(false);
  await page.getByLabel('Position in the match').fill('60');
  const scored = ({ programs: now }: GlRecord) => now.some(program => draws(program, 'scoreDark')) ? [] : ['the score of 1'];
  await drawnWhole(page, complaints, scored, 40_000);
  await forgetGlDraws(page);
  const after = await drawnWhole(page, complaints, scored, 40_000);
  expect(after.programs.some(program => draws(program, 'scoreLit'))).toBe(false);
});

test.describe('on a phone', () => {
  test.use({ viewport: { width: 390, height: 800 } });

  // The ring lies past the camera's far plane, which only the desktop's look brings nearer; the board shows one segment
  const pieces = (Object.keys(PIECES) as Piece[]).filter(piece => piece !== 'farRing' && piece !== 'scoreDark');
  /** The pieces no program has drawn that has every one of `wanted` (those of `alone`, with shaders of their own: no program at all). */
  const undrawn = ({ programs }: GlRecord, wanted: string[], alone: readonly Piece[] = []): string[] => pieces
    .filter(piece => !programs.some(program => draws(program, piece) && (alone.includes(piece) || wanted.every(name => has(program, name)))))
    .map(piece => `${piece}: not drawn`);
  const used = ({ programs }: GlRecord, names: string[]): string[] => names.filter(name => programs.some(program => name in program.uniforms));

  test('the court\'s phone copy builds and draws in the game\'s light', async ({ page }, info) => {
    test.setTimeout(TEST_LIMIT);
    const complaints = complaintsOf(page);
    const asked = await openTheater(page);

    const record = await drawnWhole(page, complaints, now => [
      ...undrawn(now, [...lit, 'gameFogB', 'gameSkyReach'], bridge),
      ...phoneShaders.filter(part => !now.programs.some(program => ownShaders[part].every(name => has(program, name)))).map(part => `${part}: not drawn`),
    ], DRAWN_LIMIT);
    expect(asked).toHaveLength(1);
    expect(asked[0]).toContain('phone=true');
    expect(used(record, heavy)).toEqual([]);
    await showsTheCourt(page, info);
    await texturesFit(page, info);
  });

  test('a phone with little memory draws it in the plain look', async ({ page }, info) => {
    test.setTimeout(TEST_LIMIT);
    await page.addInitScript(() => { Object.defineProperty(navigator, 'deviceMemory', { get: () => 2 }); });
    const complaints = complaintsOf(page);
    const asked = await openTheater(page);

    const record = await drawnWhole(page, complaints, now => undrawn(now, lit), DRAWN_LIMIT);
    expect(asked).toHaveLength(1);
    expect(asked[0]).toContain('phone=true');
    expect(used(record, [...heavy, 'gameSkyReach', 'paperWhite', 'Global_Opacity'])).toEqual([]);
    await showsTheCourt(page, info);
    await texturesFit(page, info);
  });
});
