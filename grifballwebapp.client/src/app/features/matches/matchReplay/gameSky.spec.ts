import { webgl } from '@shared/testing/spartanModels';
import { buildSkyTables, gameSkyMesh, MIE_STRENGTH, readGameSky, SCATTERING, SKY_EXPOSURE, sunInScene, TRANSMITTANCE_SIZE } from './gameSky';

describe('gameSky', () => {
  // As the render service writes it: the level's dws and the map's Light & Atmosphere settings
  const environment = {
    sun: { direction: [0, 1, 0] },
    dws: {
      atmosphere: {
        sunDiskSize: 1.5, aerosolDensity: 10000, cameraHeight: 0, sunLightColor: [1, 1, 1], rayleighScale: 22,
        rayleighMultipliedTint: [0.27, 0.46, 0.51], rayleighMultipliedTintStrength: 1, rayleighAdditiveTint: [1, 1, 1],
        rayleighAdditiveTintStrength: 0.02, mieMultipliedTint: [0.72, 0.66, 0.22], mieMultipliedTintStrength: 0.06,
      },
    },
    mapLighting: { sunDirection: { yaw: 210, pitch: 35 }, skyRendering: { rayleighIntensity: 25 } },
  };

  it('reads the level\'s atmosphere and the map\'s sky, the sun opposite the map\'s yaw at its pitch', () => {
    const sky = readGameSky(environment)!;

    expect(sky.sunDiskSize).toBe(1.5);
    expect(sky.rayleighStrength).toBe(25);
    expect(sky.rayleigh.mul).toEqual([0.27, 0.46, 0.51]);
    expect(sky.mie.mulStrength).toBeCloseTo(0.06, 6);
    // Azimuth 30 degrees (210 + 180), elevation 35: z up in the game's axes
    expect(sky.sun[2]).toBeCloseTo(Math.sin(35 * Math.PI / 180), 6);
    expect(Math.atan2(sky.sun[1], sky.sun[0]) * 180 / Math.PI).toBeCloseTo(30, 6);
  });

  it('takes the level\'s Rayleigh scale where the map sets no sky intensity, and has no sky without the level\'s dws', () => {
    expect(readGameSky({ ...environment, mapLighting: undefined })!.rayleighStrength).toBe(22);
    expect(readGameSky({ sun: {} })).toBeNull();
    expect(readGameSky(null)).toBeNull();
    expect(readGameSky({ dws: 'not an object' })).toBeNull();
  });

  it('turns the game\'s sun into the scene\'s axes (y up, the game\'s y to the scene\'s -z)', async () => {
    const THREE = await import('three');

    // + 0 makes a -0 (the game's y of 0 turned to the scene's -z) the 0 it is
    expect(sunInScene(THREE, [0, 0, 1]).toArray().map(v => v + 0)).toEqual([0, 1, 0]);
    expect(sunInScene(THREE, [0, 1, 0]).toArray().map(v => v + 0)).toEqual([0, 0, -1]);
  });

  it('keeps the values matched to the game\'s pictures in one place', () => {
    expect([MIE_STRENGTH, SKY_EXPOSURE]).toEqual([30, 3.6]);
    expect(TRANSMITTANCE_SIZE).toEqual([256, 64]);
    expect(SCATTERING.muS * SCATTERING.nu).toBe(256);
  });

  /** A renderer that keeps where each pass draws, as WebGL's would take them. */
  const recording = () => {
    let current: unknown = 'screen';
    const passes: { target: unknown, layer: number | undefined }[] = [];
    return {
      passes,
      setRenderTarget: (target: unknown, layer?: number) => { current = target; if (target !== 'screen') passes.push({ target, layer }); },
      getRenderTarget: () => current,
      render: jasmine.createSpy('render'),
    };
  };

  it('builds the transmittance table in one pass and the scattering table a layer a pass, giving the target back', async () => {
    const THREE = await import('three');
    const renderer = recording();

    const tables = buildSkyTables(THREE, renderer);

    expect(renderer.passes).toHaveSize(1 + SCATTERING.r);
    expect(renderer.passes[0].target).toBe(tables.transmittance);
    expect(renderer.passes.slice(1).map(p => p.layer)).toEqual([...Array(SCATTERING.r).keys()]);
    expect(renderer.passes.slice(1).every(p => p.target === tables.scattering)).toBeTrue();
    expect([tables.scattering.width, tables.scattering.height, tables.scattering.depth]).toEqual([SCATTERING.muS * SCATTERING.nu, SCATTERING.mu, SCATTERING.r]);
    expect(renderer.getRenderTarget()).toBe('screen');
    const freed = jasmine.createSpy('dispose');
    tables.transmittance.addEventListener('dispose', freed);
    tables.scattering.addEventListener('dispose', freed);
    tables.dispose();
    expect(freed).toHaveBeenCalledTimes(2);
  });

  it('gives its sky the level\'s settings, and the camera\'s height in the file\'s units with the court\'s lowering', async () => {
    const THREE = await import('three');
    const settings = readGameSky(environment)!;

    const sky = gameSkyMesh(THREE, recording(), settings, 2);

    const material = sky.mesh.material as InstanceType<typeof THREE.ShaderMaterial>;
    expect(material.uniforms['rayleighStrength'].value).toBe(25);
    expect(material.uniforms['mieStrength'].value).toBe(MIE_STRENGTH);
    expect(material.uniforms['exposure'].value).toBe(SKY_EXPOSURE);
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

    const tables = buildSkyTables(THREE, renderer);
    const sky = gameSkyMesh(THREE, renderer, readGameSky(environment)!, 152);
    const scene = new THREE.Scene();
    scene.add(sky.mesh);
    renderer.render(scene, new THREE.PerspectiveCamera());

    expect(error).toBe('');
    expect(sky.mesh.renderOrder).toBeLessThan(0);
    tables.dispose();
    sky.dispose();
    renderer.forceContextLoss();
    renderer.dispose();
  });
});
