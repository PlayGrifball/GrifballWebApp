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
