import { BEHIND } from './gameDepth';
import { webgl } from '@shared/testing/spartanModels';
import {
  asLevelSky, atmosphereTerms, ATMOSPHERE, BETA_O_PER_KM, BETA_R_PER_KM, buildSkyTables, gameSkyMesh, MAP_SKY_FIELDS, mapField, MIE_STRENGTH, readGameSky, SCATTERING,
  SKY_EXPOSURE, sunDirection, sunInScene, TRANSMITTANCE_SIZE,
} from './gameSky';

describe('gameSky', () => {
  // As the render service writes it: the level's dws and the map's Light & Atmosphere settings
  const environment = {
    sun: { direction: [0, 1, 0] },
    dws: {
      atmosphere: {
        sunDiskSize: 1.5, aerosolDensity: 10000, atmosphereDensity: 5, ozoneContribution: 0.6, wavelengthVariance: [0, 0, 0], cameraHeight: 0, sunLightColor: [1, 1, 1], rayleighScale: 22,
        rayleighMultipliedTint: [0.27, 0.46, 0.51], rayleighMultipliedTintStrength: 1, rayleighAdditiveTint: [1, 1, 1],
        rayleighAdditiveTintStrength: 0.02, mieMultipliedTint: [0.72, 0.66, 0.22], mieMultipliedTintStrength: 0.06,
      },
    },
    // Its raw fields: 16 and 17 (skyRendering's "intensities") are the volumetric fog's ranges, 23, 24, 27 and 30 the sky's
    mapLighting: {
      sunDirection: { yaw: 210, pitch: 35 }, skyRendering: { rayleighIntensity: 25, mieIntensity: 100 },
      fields: { 11: [25, 26, 28], 12: [8, 9], 16: 25, 17: 100, 23: 100, 24: 15, 27: 4, 30: 0.5 },
    },
  };

  it('reads the level\'s atmosphere and the map\'s sky, the sun where the game puts it for the map\'s yaw and pitch', () => {
    const sky = readGameSky(environment)!;

    expect(sky.sunDiskSize).toBe(1.5);
    // The map's Rayleigh Scale, Mie Scale and Rayleigh Multiplied Tint Strength (fields 23, 24, 27: their bits 25, 26, 28 are set)
    expect([sky.rayleighStrength, sky.mieStrength, sky.rayleigh.mulStrength]).toEqual([100, 15, 4]);
    expect(sky.rayleigh.mul).toEqual([0.27, 0.46, 0.51]);
    // Its Mie Multiplied Tint Strength (field 30) is not flagged (bit 30): the level's stands
    expect(sky.mie.mulStrength).toBeCloseTo(0.06, 6);
    expect(MAP_SKY_FIELDS.mieTintStrength).toEqual({ field: 30, bit: 30 });
    const flagged = readGameSky({ ...environment, mapLighting: { ...environment.mapLighting, fields: { ...environment.mapLighting.fields, 11: [30] } } })!;
    expect([flagged.rayleighStrength, flagged.mieStrength, flagged.rayleigh.mulStrength, flagged.mie.mulStrength]).toEqual([22, MIE_STRENGTH, 1, 0.5]);
    // A field by its id and flag: null when its bit is not set, when it is no number, or when the file has no raw fields
    expect(mapField(environment.mapLighting, 11, 25, 23)).toBe(100);
    expect(mapField(environment.mapLighting, 11, 27, 23)).toBeNull();
    expect(mapField({ fields: { 11: [25], 23: 'much' } }, 11, 25, 23)).toBeNull();
    expect(mapField({ skyRendering: { rayleighIntensity: 25 } }, 11, 25, 23)).toBeNull();
    expect(mapField(null, 11, 25, 23)).toBeNull();
    // The level's own strengths are kept beside the map's, for the sky the court reflects
    expect(sky.level).toEqual([22, MIE_STRENGTH, 1, 0.06]);
    const uniforms: Record<string, { value: unknown }> = { rayleighStrength: { value: 100 }, mieStrength: { value: 15 }, rayleighMulStrength: { value: 4 }, mieMulStrength: { value: 0.06 }, sun: { value: 'sun' } };
    const during = asLevelSky(uniforms, sky, () => [uniforms['rayleighStrength'].value, uniforms['mieStrength'].value, uniforms['rayleighMulStrength'].value, uniforms['sun'].value]);
    expect(during).toEqual([22, MIE_STRENGTH, 1, 'sun']);
    expect([uniforms['rayleighStrength'].value, uniforms['mieStrength'].value, uniforms['rayleighMulStrength'].value]).toEqual([100, 15, 4]);
    // The map's values are back even when the drawing throws
    expect(() => asLevelSky(uniforms, sky, () => { throw new Error('lost context'); })).toThrowError('lost context');
    expect(uniforms['rayleighStrength'].value).toBe(100);
    // A newer file names them (skyRendering.rayleighScale, ...): the name is read before the raw field, under the same flag
    const named = { ...environment.mapLighting, skyRendering: { rayleighScale: 90, mieScale: 12, rayleighTintStrength: 3, mieTintStrength: 0.2 } };
    const newer = readGameSky({ ...environment, mapLighting: named })!;
    expect([newer.rayleighStrength, newer.mieStrength, newer.rayleigh.mulStrength]).toEqual([90, 12, 3]);
    expect(newer.mie.mulStrength).toBeCloseTo(0.06, 6);
    expect(mapField(named, 11, 25, 23, 90)).toBe(90);
    expect(mapField(named, 11, 27, 23, 90)).toBeNull();
    // An older file's skyRendering.rayleighIntensity (field 16) is never the sky's strength
    expect(readGameSky({ ...environment, mapLighting: { ...environment.mapLighting, fields: { 11: [], 12: [8, 9], 16: 25, 17: 100 } } })!.rayleighStrength).toBe(22);
    // The map's yaw is the dws sun's azimuth and its pitch the latitude modifier: 55 degrees up (90 - 35), as the
    // game's own code gives for 210 and 35 (its light direction (-0.28679, 0.49673, -0.81915), emulated)
    expect(sky.sun[0]).toBeCloseTo(0.28679, 5);
    expect(sky.sun[1]).toBeCloseTo(-0.49673, 5);
    expect(sky.sun[2]).toBeCloseTo(0.81915, 5);
    // No dws sun in this file: white at the default intensity of 5
    expect(sky.sunLight).toEqual([5, 5, 5]);
  });

  it('puts the sun by the game\'s formula: the level\'s own, a time of day, a season', () => {
    // The Forge canvas's own sun (time 0, latitude 65, azimuth 230): 25 degrees up
    const level = sunDirection(0, 65, 230, 0);
    expect(level[0]).toBeCloseTo(0.69427, 5);
    expect(level[1]).toBeCloseTo(-0.58256, 5);
    expect(level[2]).toBeCloseTo(0.42262, 5);
    // Latitude 0 at time 0 is straight up; a quarter day on it is on the horizon; the time wraps at 180
    expect(sunDirection(0, 0, 0, 0)).toEqual([0, 0, 1]);
    expect(sunDirection(90, 0, 0, 0)[2]).toBeCloseTo(0, 9);
    expect(sunDirection(270, 0, 0, 0)).toEqual(sunDirection(-90, 0, 0, 0));
    // The season is added to the height before normalizing: it lifts the sun
    expect(sunDirection(0, 65, 230, 0.5)[2]).toBeGreaterThan(level[2]);
  });

  it('takes the map\'s sun direction, intensity and color only where the map\'s flags override the level\'s', () => {
    const sun = { color: [0.8, 0.6, 0.4], intensity: 5, intensityEvScalar: 1, timeOfDayAngle: 0, latitudeModifier: 65, azimuth: 230, seasonModifier: 0 };
    const dws = { ...environment.dws, sun };
    const map = { sunDirection: { yaw: 210, pitch: 35 }, sunIntensity: 2, sunColorIndex: 103 };

    // Flag sets as Sigma Stadium's: the intensity (0) and the color (1) in the first, the yaw (8) and pitch (9) in the second
    const overriding = readGameSky({ dws, mapLighting: { ...map, fields: { 11: [0, 1, 3, 5], 12: [8, 9] } } })!;
    expect(overriding.sun[2]).toBeCloseTo(0.81915, 5);
    // The Forge palette's eggshell x the map's intensity x 2 to the level's EV scalar
    expect(overriding.sunLight[0]).toBeCloseTo(0.875138 * 2 * 2, 6);
    expect(overriding.sunLight[2]).toBeCloseTo(0.68002 * 2 * 2, 6);

    // No flags set: the level's own sun, 25 degrees up, in its color and intensity
    const level = readGameSky({ dws, mapLighting: { ...map, fields: { 11: [], 12: [] } } })!;
    expect(level.sun[2]).toBeCloseTo(0.42262, 5);
    expect(level.sunLight).toEqual([0.8 * 10, 0.6 * 10, 0.4 * 10]);
    // The first set's bit 2 turns the whole direction; a color index outside the palette read here keeps the level's color
    const turned = readGameSky({ dws, mapLighting: { ...map, sunColorIndex: 7, fields: { 11: [0, 1, 2], 12: [] } } })!;
    expect(turned.sun[2]).toBeCloseTo(0.81915, 5);
    expect(turned.sunLight).toEqual([0.8 * 4, 0.6 * 4, 0.4 * 4]);
  });

  it('puts Sigma Stadium\'s sun, from its file\'s own flag sets, where the game\'s picture has it and lights the floor', async () => {
    const THREE = await import('three');
    // MEASURED: toward the sun (game axes) in a screenshot of the game looking down at the court toward the sun (the
    // camera solved from six court points, 3 px): the mean of four readings, each within 3.3 degrees of the map's sun
    // and 32 to 37 degrees from the level's: the shadow of a corner post on the floor, of two corner posts on the lake
    // bed under the water (ray cast in the court's file), and the mirror direction of the sun's glint on the water
    const measured = [0.279, -0.490, 0.826];
    // The level's dws sun and the map's lighting as the court's file carries them: its flag sets whole
    const sun = { color: [0.814847, 0.597202, 0.417885], intensity: 5, intensityEvScalar: 0, timeOfDayAngle: 0, latitudeModifier: 65, azimuth: 230, seasonModifier: 0 };
    const fields = { 11: [0, 1, 3, 5, 21, 23, 24, 25, 26, 28, 31], 12: [0, 1, 2, 3, 4, 5, 6, 8, 9] };
    const sky = readGameSky({ dws: { ...environment.dws, sun }, mapLighting: { sunDirection: { yaw: 210, pitch: 35 }, sunIntensity: 5, sunColorIndex: 103, fields } })!;
    const degrees = (a: readonly number[], b: readonly number[]) => Math.acos((a[0] * b[0] + a[1] * b[1] + a[2] * b[2]) / (Math.hypot(...a) * Math.hypot(...b))) * 180 / Math.PI;

    // The map's sun (55 degrees up) is within a degree of the measured one; the level's (25 degrees up) is not near it
    expect(degrees(sky.sun, measured)).toBeLessThan(1);
    expect(degrees(sunDirection(0, 65, 230, 0), measured)).toBeGreaterThan(30);
    // Neither is the pitch added to (or taken from) the level's latitude: those suns are under the horizon or 4 degrees off
    expect(sunDirection(0, 65 + 35, 210, 0)[2]).toBeLessThan(0);
    expect(degrees(sunDirection(0, 65 - 35, 210, 0), measured)).toBeGreaterThan(degrees(sky.sun, measured) + 3);
    // In the game a 16.9 unit corner post's shadow on the floor is 11 to 12 units long, toward the scene's -x and +z
    const toward = sunInScene(THREE, sky.sun), length = 16.9 / toward.y;
    expect(Math.hypot(toward.x, toward.z) * length).toBeCloseTo(11.8, 1);
    expect(toward.x).toBeGreaterThan(0);
    expect(toward.z).toBeLessThan(0);
    // The map's own sun light: the Forge palette's eggshell at its intensity of 5, with nothing taken off for the air
    expect(sky.sunLight[0]).toBeCloseTo(4.37569, 5);
    expect(sky.sunLight[1]).toBeCloseTo(4.13863, 5);
    expect(sky.sunLight[2]).toBeCloseTo(3.4001, 5);
  });

  it('takes the level\'s Rayleigh scale where the map sets no sky intensity, and has no sky without the level\'s dws', () => {
    expect(readGameSky({ ...environment, mapLighting: undefined })!.rayleighStrength).toBe(22);
    expect(readGameSky({ sun: {} })).toBeNull();
    expect(readGameSky(null)).toBeNull();
    expect(readGameSky({ dws: 'not an object' })).toBeNull();
  });

  it('turns the game\'s sun into the scene\'s axes as a court\'s file is turned (y up, the game\'s x to the scene\'s -z, its y to -x)', async () => {
    const THREE = await import('three');

    // + 0 makes a -0 the 0 it is
    expect(sunInScene(THREE, [0, 0, 1]).toArray().map(v => v + 0)).toEqual([0, 1, 0]);
    expect(sunInScene(THREE, [0, 1, 0]).toArray().map(v => v + 0)).toEqual([-1, 0, 0]);
    expect(sunInScene(THREE, [1, 0, 0]).toArray().map(v => v + 0)).toEqual([0, 0, -1]);
  });

  it('keeps the values matched to the game\'s pictures in one place, and the precompute\'s exact ones', () => {
    expect(MIE_STRENGTH).toBe(150);
    // 2 to the dws's sky exposure offset of 0 stops: the camera's own exposure is the display transform's
    expect(SKY_EXPOSURE).toBe(1);
    expect(TRANSMITTANCE_SIZE).toEqual([256, 64]);
    expect(SCATTERING.muS * SCATTERING.nu).toBe(256);
    // The game's own, in its km: 6360, 6420 and 6421, a 1.2 Mie scale height, 0.004 and 0.00444 per km, 0.1 reflectance
    expect([ATMOSPHERE.rg, ATMOSPHERE.rt, ATMOSPHERE.rl, ATMOSPHERE.hm]).toEqual([6360, 6420, 6421, 1.2]);
    expect([ATMOSPHERE.betaMSca, ATMOSPHERE.betaMEx]).toEqual([0.004, 0.00444]);
  });

  it('reads the level\'s atmosphere density, ozone contribution and wavelength variance, with the dws\'s defaults without them', () => {
    const sky = readGameSky(environment)!;
    expect([sky.atmosphereDensity, sky.ozoneContribution, sky.wavelengthVariance]).toEqual([5, 0.6, [0, 0, 0]]);

    const bare = readGameSky({ dws: { atmosphere: {} } })!;
    expect([bare.atmosphereDensity, bare.ozoneContribution, bare.wavelengthVariance]).toEqual([5, 0.6, [0, 0, 0]]);
  });

  /** Each of an array's values within a relative 1e-9 of the expected. */
  const near = (actual: readonly number[], expected: readonly number[]) => {
    expect(actual).toHaveSize(expected.length);
    actual.forEach((value, i) => expect(Math.abs(value - expected[i])).toBeLessThanOrEqual(Math.abs(expected[i]) * 1e-9));
  };

  it('takes the Rayleigh scale height (km) from the density plus 8, the ozone beta times its contribution, and the variance onto betaR', () => {
    const level = atmosphereTerms({ atmosphereDensity: 5, ozoneContribution: 0.6, wavelengthVariance: [0, 0, 0] });
    expect(level.hr).toBe(13);
    near(level.betaR, BETA_R_PER_KM);
    near(level.betaO, BETA_O_PER_KM.map(b => b * 0.6));

    const other = atmosphereTerms({ atmosphereDensity: 0, ozoneContribution: 1, wavelengthVariance: [0.001, -0.002, 0] });
    expect(other.hr).toBe(8);
    near(other.betaR, [0.0058 + 0.001, 0.0135 - 0.002, 0.0331]);
    near(other.betaO, [0.0020556, 0.0049788, 0.0002136]);
  });

  /** A pass the recording renderer saw: where it drew, and the shader's uniforms as they were then. */
  interface Pass { target: { texture: { name: string }, addEventListener: (type: string, listener: () => void) => void }, layer: number, uniforms: Record<string, unknown> }

  /** A renderer that keeps where each pass draws and with what, as WebGL's would take them, and which targets are released. */
  const recording = (failAt = -1) => {
    let current: unknown = 'screen', layer = 0;
    const passes: Pass[] = [];
    const disposed = new Set<unknown>();
    return {
      passes, disposed, autoClear: true,
      setRenderTarget: (target: unknown, at = 0) => { current = target; layer = at; },
      getRenderTarget: () => current,
      render: (scene: { children: unknown[] }) => {
        if (current === 'screen') return;
        const target = current as Pass['target'];
        if (!passes.some(p => p.target === target)) target.addEventListener('dispose', () => disposed.add(target));
        passes.push({ target, layer, uniforms: Object.fromEntries(Object.entries((scene.children[0] as { material: { uniforms: Record<string, { value: unknown }> } }).material.uniforms).map(([k, u]) => [k, u.value])) });
        if (passes.length === failAt) throw new Error('lost context');
      },
    };
  };

  const atmosphere = { atmosphereDensity: 5, ozoneContribution: 0.6, wavelengthVariance: [0, 0, 0] as [number, number, number] };
  const layers = (name: string) => Array<string>(SCATTERING.r).fill(name);

  // The game runs its higher orders too, but its host code (0x140a7b1bc) keeps only the table copyInscatter1 wrote: the
  // later orders' deltaSR is never added, and copyInscatterN only copies that table between its ping-pong pair
  it('builds the tables the game\'s sky reads: transmittance (then its copy for the sky) and the first order of in-scattering only', async () => {
    const THREE = await import('three');
    const renderer = recording();

    const tables = buildSkyTables(THREE, renderer, atmosphere);

    const expected = ['transmittance', 'skyTransmittance', ...layers('deltaSR').flatMap(n => [n, 'deltaSM']), ...layers('skyScattering')];
    expect(renderer.passes.map(p => p.target.texture.name)).toEqual(expected);
    // A 3D table is written a layer a pass, in order
    const written = (name: string) => renderer.passes.filter(p => p.target.texture.name === name).map(p => p.layer);
    expect(written('skyScattering')).toEqual([...Array(SCATTERING.r).keys()]);
    expect(renderer.passes.filter(p => p.target.texture.name === 'deltaSM').map(p => p.uniforms['mieOutput'])).toEqual(Array(SCATTERING.r).fill(1));
    expect(renderer.passes[1].target).toBe(tables.transmittance);
    const last = renderer.passes[renderer.passes.length - 1];
    expect(last.target).toBe(tables.scattering);
    expect([tables.scattering.width, tables.scattering.height, tables.scattering.depth]).toEqual([SCATTERING.muS * SCATTERING.nu, SCATTERING.mu, SCATTERING.r]);
    // The sky reads both tables filtered, as the game's trilinear sampler does (a 3D texture is nearest unless told:
    // its rows then show as bands across the sky)
    for (const table of [tables.transmittance, tables.scattering]) {
      expect([table.texture.minFilter, table.texture.magFilter]).toEqual([THREE.LinearFilter, THREE.LinearFilter]);
    }
    expect(renderer.getRenderTarget()).toBe('screen');
    expect(renderer.autoClear).toBeTrue();
  });

  it('draws every pass with the level\'s scale height and betas, and releases every intermediate but keeps the two tables until told', async () => {
    const THREE = await import('three');
    const renderer = recording();
    const level = { atmosphereDensity: 7, ozoneContribution: 0.5, wavelengthVariance: [0.001, 0, 0] as [number, number, number] };

    const tables = buildSkyTables(THREE, renderer, level);

    const terms = atmosphereTerms(level);
    expect(terms.hr).toBe(15);
    for (const pass of renderer.passes) {
      expect(pass.uniforms['hr']).toBe(15);
      expect((pass.uniforms['betaR'] as { toArray: () => number[] }).toArray()).toEqual(terms.betaR);
      expect((pass.uniforms['betaO'] as { toArray: () => number[] }).toArray()).toEqual(terms.betaO);
    }
    const names = [...new Set(renderer.passes.map(p => p.target.texture.name))];
    expect(names).toEqual(['transmittance', 'skyTransmittance', 'deltaSR', 'deltaSM', 'skyScattering']);
    const released = (name: string) => renderer.passes.filter(p => p.target.texture.name === name).every(p => renderer.disposed.has(p.target));
    expect(['transmittance', 'deltaSR', 'deltaSM'].map(released)).toEqual([true, true, true]);
    expect(['skyTransmittance', 'skyScattering'].map(released)).toEqual([false, false]);
    tables.dispose();
    expect(['skyTransmittance', 'skyScattering'].map(released)).toEqual([true, true]);
  });

  it('releases the tables too when a pass fails', async () => {
    const THREE = await import('three');
    const renderer = recording(3);

    expect(() => buildSkyTables(THREE, renderer, atmosphere)).toThrowError('lost context');

    // The transmittance, its half-float copy and the deltaSR it had drawn into are released, and the scene's own target is given back
    expect(renderer.passes.map(p => renderer.disposed.has(p.target))).toEqual([true, true, true]);
    expect(renderer.getRenderTarget()).toBe('screen');
  });

  it('gives its sky the level\'s settings, and the camera\'s height in the file\'s units with the court\'s lowering', async () => {
    const THREE = await import('three');
    const settings = readGameSky(environment)!;

    const sky = gameSkyMesh(THREE, recording(), settings, 2);

    const material = sky.mesh.material as InstanceType<typeof THREE.ShaderMaterial>;
    expect(material.uniforms['rayleighStrength'].value).toBe(100);
    expect(material.uniforms['mieStrength'].value).toBe(15);
    expect(material.uniforms['rayleighMulStrength'].value).toBe(4);
    // A file without the map's raw fields: the level's Mie scale (what it names the sky's "intensities" are the volumetric fog's ranges)
    expect(readGameSky({ ...environment, mapLighting: { skyRendering: { mieIntensity: 100 } } })!.mieStrength).toBe(MIE_STRENGTH);
    expect(readGameSky({ dws: { atmosphere: { mieScale: 120 } } })!.mieStrength).toBe(120);
    expect(material.uniforms['exposure'].value).toBe(SKY_EXPOSURE);
    // The camera's exposure multiplies it as pvExposure does: 2 to it
    const brighter = gameSkyMesh(THREE, recording(), settings, 0, 2);
    expect((brighter.mesh.material as InstanceType<typeof THREE.ShaderMaterial>).uniforms['exposure'].value).toBeCloseTo(4 * SKY_EXPOSURE, 9);
    brighter.dispose();
    expect(material.uniforms['sunDiskSize'].value).toBe(1.5);
    expect(material.uniforms['sun'].value.toArray()).toEqual(settings.sun);
    const camera = new THREE.PerspectiveCamera();
    camera.position.set(1, 4.096, 3);
    camera.updateMatrixWorld();
    sky.mesh.onBeforeRender(null as never, null as never, camera, null as never, null as never, null as never);
    expect(material.uniforms['cameraZ'].value).toBeCloseTo(2, 6);
    expect(material.uniforms['cameraWorld'].value.elements).toEqual(camera.matrixWorld.elements);
    expect(sky.mesh.name).toBe('game-sky');
    const freed = jasmine.createSpy('dispose');
    material.addEventListener('dispose', freed);
    sky.dispose();
    expect(freed).toHaveBeenCalledTimes(1);
  });

  // Builds the tables and compiles the sky with WebGL, and gives the context back
  it('builds its tables and draws, where the browser can draw WebGL', async () => {
    if (!webgl) { pending('This browser has no WebGL.'); return; }
    const THREE = await import('three');
    const renderer = new THREE.WebGLRenderer({ canvas: document.createElement('canvas') });
    let error = '';
    renderer.debug.onShaderError = (gl, program, vertex, fragment) => { error += `${gl.getShaderInfoLog(vertex)} ${gl.getShaderInfoLog(fragment)}`; };

    const tables = buildSkyTables(THREE, renderer, atmosphere);
    const sky = gameSkyMesh(THREE, renderer, readGameSky(environment)!, 152);
    const scene = new THREE.Scene();
    scene.add(sky.mesh);
    renderer.render(scene, new THREE.PerspectiveCamera());

    expect(error).toBe('');
    expect([sky.mesh.renderOrder, sky.mesh.material.depthTest]).toEqual([BEHIND.sky, true]);
    // The sky, its stars over it, its band over them, all after the court (whose pieces are 0)
    expect([0, BEHIND.sky, BEHIND.stars, BEHIND.band]).toEqual([0, BEHIND.sky, BEHIND.stars, BEHIND.band].sort((a, b) => a - b));
    tables.dispose();
    sky.dispose();
    renderer.forceContextLoss();
    renderer.dispose();
  });
});
