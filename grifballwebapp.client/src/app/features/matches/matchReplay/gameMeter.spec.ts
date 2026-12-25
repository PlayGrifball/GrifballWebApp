import type { Material, ShaderMaterial } from 'three';
import { webgl } from '@shared/testing/spartanModels';
import { EXPOSURE_RANGE_EV } from './gameDisplay';
import { easedExposure, GAME_METER, gameMeter, METER_DIRECT, METER_EVERY_SECONDS, METER_PATCH, METER_REACH, METER_SIZE, METER_TILES, meteredExposure, meteredFragment, meteredSky, MeterRenderer, tileLights } from './gameMeter';

/** The tiles' light at two of the owner's pictures of Sigma Stadium (8: across the floor at the towers; 15: from a corner), of a model of the game's lighting drawn at -1 stop. */
const TILES = {
  across: [4.031, 4.031, 4.031, 4.031, 4.031, 4.031, 4.031, 4.025, 0.139, 0.241, 0.186, 3.227, 4.031, 2.691, 0.293, 4.027, 4.031, 3.012, 0.199, 0.114, 0.143, 0.221, 2.778, 4.013, 0.039, 0.247, 0.478, 0.506, 0.221, 0.098, 0.111, 0.12, 0.16, 3.132, 0.052, 0.031, 0.212, 0.276, 0.053, 0.088, 0.064, 0.099, 0.112, 0.09, 0.283, 0.043, 0.032, 0.231, 0.318, 0.058, 0.074, 0.049, 0.095, 0.111, 0.134, 0.368, 0.368, 0.387, 0.708, 0.451, 0.44, 0.675, 0.472, 0.493, 0.496, 0.495, 1.298, 1.338, 1.331, 1.344, 1.364, 1.364, 1.364, 1.344, 1.331, 1.343, 1.3],
  corner: [2.033, 4.029, 2.473, 4.019, 1.086, 0.168, 0.453, 0.262, 0.127, 0.205, 1.513, 0.328, 0.413, 0.239, 0.245, 0.118, 0.149, 0.186, 0.194, 0.118, 0.373, 1.065, 0.282, 0.09, 0.057, 0.104, 0.103, 0.11, 0.202, 0.222, 0.106, 0.159, 0.79, 0.317, 0.065, 0.064, 0.047, 0.082, 0.127, 0.092, 0.119, 0.112, 0.252, 0.886, 0.257, 0.172, 0.325, 0.105, 0.096, 0.09, 0.104, 0.262, 0.365, 0.171, 0.884, 1.151, 1.202, 1.227, 1.268, 1.281, 1.273, 1.269, 1.243, 1.209, 0.985, 0.739, 1.472, 1.487, 1.51, 1.528, 1.544, 1.544, 1.544, 1.543, 1.522, 1.507, 1.494],
};

describe('gameMeter', () => {
  /** Lets the readings that are ready arrive. */
  const arrive = () => new Promise(resolve => setTimeout(resolve));

  it('is on: nearer to the game\'s own exposures than the fixed one', () => {
    expect(GAME_METER).toBeTrue();
  });

  it('asks for the exposure the game\'s own meter does, from its tiles\' light', () => {
    // Worked out apart from this code, from the shader's listing
    expect(meteredExposure(TILES.across, -1)).toBeCloseTo(-0.6815, 3);
    expect(meteredExposure(TILES.corner, -1)).toBeCloseTo(-0.1923, 3);
    // An even light of 2^-0.5 is what it aims at, whatever the exposure it was seen at
    expect(meteredExposure(new Array(77).fill(2 ** -0.5), 0.25)).toBeCloseTo(0.25, 4);
  });

  it('takes each tile\'s middle light from its steps, between two when they are split', () => {
    const [across, down] = METER_TILES;
    const width = across * 4, steps = new Uint8Array(width * down * 4).fill(63);
    // The first tile: half its 16 pixels in step 10, half in step 20; the 40th percentile is 6 of the 8 in step 10
    for (let y = 0; y < 4; y++) for (let x = 0; x < 4; x++) steps[y * width + x] = y < 2 ? 10 : 20;

    const lights = tileLights(steps, width);

    expect(lights).toHaveSize(77);
    expect(lights[0]).toBeCloseTo((10.75 + 20 + 20.125) / 3 / 63 * METER_REACH, 5);
    expect(lights[1]).toBeCloseTo((63 + (6 + 8 + 9) / 16 / 3) / 63 * METER_REACH, 5);
  });

  describe('easing', () => {
    const settled = (target: number) => {
      const eased = easedExposure(EXPOSURE_RANGE_EV);
      for (let i = 0; i < 6; i++) eased.aim(target, 0);
      return eased;
    };

    it('starts on the first targets at once, within the level\'s range, and does not move before them', () => {
      const eased = easedExposure(EXPOSURE_RANGE_EV);
      eased.step(1, 0);
      expect(eased.value).toBe(-1);
      eased.aim(0, 0);
      expect(eased.value).toBeCloseTo(-0.1, 6);
      eased.aim(0, 0);
      expect(eased.value).toBe(0);
      expect(settled(-3).value).toBe(-1);
      expect(settled(3).value).toBe(1);
    });

    it('then goes 1.5 times the difference a second, at most a tenth of a stop a frame', () => {
      const eased = settled(0);
      eased.aim(-0.5, 1);
      eased.step(0.02, 1.2);
      expect(eased.value).toBeCloseTo(-0.5 * 1.5 * 0.02, 6);
      eased.aim(-1, 1.3);
      eased.step(0.1, 1.5);
      expect(eased.value).toBeCloseTo(-0.015 - 0.1, 6);
      // And up as down
      const up = settled(0);
      up.aim(0.5, 1);
      up.step(0.02, 1.2);
      expect(up.value).toBeCloseTo(0.5 * 1.5 * 0.02, 6);
    });

    it('holds while the last tenth of a second\'s targets lie on both sides of it', () => {
      const eased = settled(0);
      eased.aim(0.4, 1);
      eased.aim(-0.4, 1.05);
      eased.step(0.02, 1.06);
      expect(eased.value).toBe(0);
      // The upward one is old enough now
      eased.step(0.02, 1.12);
      expect(eased.value).toBeLessThan(0);
    });

    it('goes to the light of a jump\'s new view at once', () => {
      const eased = settled(0);
      eased.jump();
      eased.step(1, 1);
      expect(eased.value).toBe(0);
      eased.aim(-1, 1.1);
      eased.aim(-1, 1.15);
      eased.aim(-1, 1.2);
      expect(eased.value).toBe(-1);
      // A light that will not settle does not keep it from easing
      const restless = easedExposure(EXPOSURE_RANGE_EV);
      for (let i = 0; i < 6; i++) restless.aim(i % 2, 0);
      const last = restless.value;
      restless.aim(0, 1);
      restless.step(0.02, 1);
      expect(Math.abs(restless.value - last)).toBeLessThanOrEqual(0.1);
    });
  });

  it('counts a light on a surface as the sun\'s pass turns it back: by the surface\'s shine, and less of it seen flatly', () => {
    // As the game's listing has them: what is mirrored by the light's angle to the half way, not the eye's; the two flat angles; a rough one a third less
    for (const line of [
      'float low = min( f0, smooth1 ) + max( f0 - smooth1, 0.0 ) * smooth1, e = mix( low, f0, metal );',
      'float fresnel = e + ( max( smooth1, e ) - e ) * pow( 1.0 - lh, 5.0 ), d = rough * ( 2.0 * lh * lh + 0.5 ) - 1.0;',
      'return nl * ( 1.0 - rough / 3.0 ) * ( 1.0 + d * pow( 1.0 - nl, 5.0 ) ) * ( 1.0 + d * pow( 1.0 - nv, 5.0 ) ) * ( 1.0 - fresnel );',
    ]) expect(METER_DIRECT).toContain(line);
    const metered = meteredFragment('void main() {\n#include <metalnessmap_fragment>\n#include <lights_fragment_begin>\n#include <opaque_fragment>\n}', 'RE_Direct( directLight, at, material, reflectedLight );')!;
    expect(metered.indexOf(METER_DIRECT)).toBeLessThan(metered.indexOf('void main() {'));
    expect(metered).toContain('* gameMeterShare( directLight.direction, geometryNormal, geometryViewDir, diffuseColor.rgb, metalnessFactor, roughnessFactor );');
  });

  it('writes the light on a solid piece into its alpha, whatever joined its shader before, and leaves one it does not know', () => {
    const lights = 'if ( near ) RE_Direct( directLight, at, material, reflectedLight );\nRE_Direct( directLight, at, material, reflectedLight );';
    const own = 'void main() {\n#include <metalnessmap_fragment>\n#include <lights_fragment_begin>\n#include <opaque_fragment>\n}';

    const metered = meteredFragment(own, lights)!;

    expect(metered.match(/\{ gameMeterDirect \+= [^{}]*RE_Direct\( directLight, at, material, reflectedLight \); \}/g)).toHaveSize(2);
    expect(metered).toContain('gl_FragColor.a =');
    expect(metered).toContain('float meterOcclusion = 1.0;');
    // The occlusion and a rock's grain take from it as from the picture, and what is mirrored is taken off once
    const occluded = meteredFragment(`float gameAoSeen = 1.0;\nfloat gameKept( int a ) { return 1.0; }\n${own}`, lights)!;
    expect(occluded).toContain('float meterOcclusion = min( gameAoSeen, gameAoGrain );');
    expect(occluded.match(/roughnessFactor \) \* gameAoLeft\( gameAoLight, geometryNormal, directLight\.direction \);/g)).toHaveSize(2);
    expect(occluded).toContain('/ max( gameKept( material, geometryNormal, geometryViewDir ), 0.001 ) * meterOcclusion * ( 1.0 - meterF )');
    expect([metered.includes('gameAoLeft'), metered.includes('gameKept')]).toEqual([false, false]);
    expect(meteredFragment(metered, lights)).toBeNull();
    expect(meteredFragment(own, 'nothing lit')).toBeNull();
    expect(meteredFragment('void main() {}', lights)).toBeNull();
    expect(meteredSky('void main() { gl_FragColor = vec4(1.0); }\n')).toMatch(/vec4\(1\.0\); {3}gl_FragColor\.a = 4\.0 \* dot\(gl_FragColor\.rgb, vec3\(0\.3086, 0\.6094, 0\.082\)\);\n\}$/);
  });

  /** A meter of a frame whose light is all one step, its clock and camera the test's. */
  const metering = async (read?: MeterRenderer['readRenderTargetPixelsAsync'], more: object = {}) => {
    const THREE = await import('three');
    const time = { now: 0 };
    const exposed = { value: 0.5 };
    const renderer = { setRenderTarget: jasmine.createSpy('setRenderTarget'), render: jasmine.createSpy('render'), readRenderTargetPixelsAsync: read, ...more };
    const meter = gameMeter(THREE, renderer, new THREE.Texture(), exposed, EXPOSURE_RANGE_EV, () => time.now);
    const scene = new THREE.Scene(), camera = new THREE.PerspectiveCamera();
    const frame = async (seconds = 0.02) => {
      time.now += seconds * 1000;
      scene.updateMatrixWorld(true);
      camera.updateMatrixWorld(true);
      meter.look(scene, camera);
      meter.measure();
      await arrive();
    };
    return { THREE, exposed, renderer, meter, scene, camera, frame };
  };
  const filled = (step: { now: number }) => (_t: unknown, _x: number, _y: number, _w: number, _h: number, buffer: Uint8Array) => {
    buffer.fill(step.now);
    return Promise.resolve(buffer);
  };

  it('measures each frame and gives the display its exposure: at once at first and after a jump, eased between', async () => {
    // Step 0 is as good as dark: the most the range has; 63 the least
    const step = { now: 0 };
    const { exposed, renderer, meter, camera, frame } = await metering(filled(step));

    for (let i = 0; i < 8; i++) await frame();
    expect(exposed.value).toBeCloseTo(2, 5);
    expect(renderer.setRenderTarget.calls.mostRecent().args).toEqual([meter.target]);
    expect([meter.target.width, meter.target.height]).toEqual([...METER_SIZE]);

    // The light changes under a still camera: slowly
    step.now = 63;
    for (let i = 0; i < 10; i++) await frame();
    expect(meter.eased.value).toBeLessThan(1);
    expect(meter.eased.value).toBeGreaterThan(0);

    // The camera jumps: at once
    camera.position.set(20, 0, 0);
    for (let i = 0; i < 6; i++) await frame();
    expect(exposed.value).toBeCloseTo(0.5, 5);
    // It turns away in one frame: at once too
    step.now = 0;
    camera.rotation.set(0, 1, 0);
    for (let i = 0; i < 6; i++) await frame();
    expect(exposed.value).toBeCloseTo(2, 5);
    meter.dispose();
  });

  it('measures ten times a second once a view has settled, and every frame after a jump until it has', async () => {
    const read = jasmine.createSpy('read').and.callFake(filled({ now: 30 }));
    const { meter, camera, frame } = await metering(read);
    for (let n = 0; n < 12 && !meter.eased.settled; n++) await frame();
    expect(meter.eased.settled).toBeTrue();
    read.calls.reset();
    // A second and some, 40 frames of it a second
    for (let n = 0; n < 48; n++) await frame(METER_EVERY_SECONDS / 4);
    expect(read).toHaveBeenCalledTimes(12);

    camera.position.x += 100;
    read.calls.reset();
    await frame();
    expect(read).withContext('the new view at once').toHaveBeenCalledTimes(1);
    meter.dispose();
  });

  it('asks for one reading at a time, and takes none of the view before a jump', async () => {
    const waiting: (() => void)[] = [];
    const { renderer, meter, camera, frame } = await metering((_t, _x, _y, _w, _h, buffer) => new Promise(resolve => waiting.push(() => { buffer.fill(0); resolve(buffer); })));

    await frame();
    await frame();
    expect(renderer.render).toHaveBeenCalledTimes(1);
    camera.position.set(20, 0, 0);
    await frame();
    waiting[0]();
    await arrive();
    expect(meter.eased.value).toBe(-1);
    await frame();
    waiting[1]();
    await arrive();
    expect(meter.eased.value).toBeGreaterThan(0.5);
    meter.dispose();
  });

  it('says when no reading is underway: at once before the first, and after one that failed', async () => {
    const waiting: (() => void)[] = [];
    const { meter, frame } = await metering((_t, _x, _y, _w, _h, buffer) => new Promise(resolve => waiting.push(() => resolve(buffer))));
    await expectAsync(meter.settled()).toBeResolved();

    await frame();
    let settled = false;
    const waited = meter.settled().then(() => { settled = true; });
    await arrive();
    expect(settled).toBeFalse();
    waiting[0]();
    await waited;
    meter.dispose();

    const lost = await metering(() => Promise.reject(new Error('lost')));
    await lost.frame();
    await expectAsync(lost.meter.settled()).toBeResolved();
    lost.meter.dispose();
  });

  it('starts anew after a drawing with nothing in it, whose reading may still come', async () => {
    const waiting: (() => void)[] = [], step = { now: 0 };
    const { exposed, meter, frame } = await metering((_t, _x, _y, _w, _h, buffer) => new Promise(resolve => waiting.push(() => { buffer.fill(step.now); resolve(buffer); })));
    const next = async () => {
      waiting.pop()!();
      await arrive();
    };

    // Black: the camera opens up for it
    await frame();
    await next();
    expect(meter.eased.value).toBeGreaterThan(0.5);
    await frame();
    meter.restart();
    expect([meter.eased.value, exposed.value]).toEqual([-1, 0.5]);
    await next();
    expect(meter.eased.value).toBe(-1);
    // The first light picture is taken at once, as at the start
    step.now = 63;
    await frame();
    await next();
    expect(meter.eased.value).toBe(-1);
    meter.dispose();
  });

  it('takes a reading at the start of a later frame, before that frame\'s exposure, where the card can be asked', async () => {
    const card = { done: false, pictures: 0 };
    const gl = {
      SIGNALED: 1, createBuffer: () => ({}), bindBuffer: () => undefined, bufferData: () => undefined, deleteBuffer: () => undefined, deleteSync: () => undefined, flush: () => undefined,
      readPixels: () => undefined, getBufferSubData: () => { card.pictures++; }, fenceSync: () => ({}), getSyncParameter: () => Number(card.done), isContextLost: () => false,
    };
    const { exposed, renderer, meter, frame } = await metering(undefined, { getContext: () => gl });
    await frame();
    await frame();
    expect([card.pictures, exposed.value]).toEqual([0, 0.5]);
    expect(renderer.render).toHaveBeenCalledTimes(1);
    // All dark: the camera opens up, in the very frame that finds the reading there
    card.done = true;
    await frame();
    expect(card.pictures).toBe(1);
    expect(exposed.value).toBeGreaterThan(1);
    await meter.settled();
    expect(card.pictures).toBe(2);
    meter.dispose();
  });

  it('stays at the range\'s minimum when the light cannot be read, and asks no more', async () => {
    for (const read of [undefined, () => Promise.reject(new Error('lost'))]) {
      const { exposed, renderer, frame } = await metering(read);
      await frame();
      await frame();
      await frame();
      expect(exposed.value).toBe(0.5);
      expect(renderer.render).toHaveBeenCalledTimes(1);
    }
  });

  it('has the solid pieces and the sky write their light, and what lies over them cover it by its opacity', async () => {
    const { THREE, exposed, scene, meter, frame } = await metering(filled({ now: 10 }));
    const add = (material: Material, name = '') => {
      const mesh = new THREE.Mesh(new THREE.BufferGeometry(), material);
      mesh.name = name;
      scene.add(mesh);
      return material;
    };
    const solid = add(new THREE.MeshStandardMaterial());
    const cut = add(new THREE.MeshStandardMaterial({ alphaToCoverage: true }));
    const glass = add(new THREE.MeshStandardMaterial({ transparent: true }));
    const smoke = add(new THREE.MeshBasicMaterial({ transparent: true, premultipliedAlpha: true }));
    const glow = add(new THREE.MeshBasicMaterial({ transparent: true, blending: THREE.CustomBlending, blendSrc: THREE.SrcAlphaFactor, blendDst: THREE.OneFactor }));
    const tint = add(new THREE.MeshBasicMaterial({ transparent: true, blending: THREE.MultiplyBlending, premultipliedAlpha: true }));
    const sky = add(new THREE.ShaderMaterial({ fragmentShader: 'void main() { gl_FragColor = vec4(1.0); }' }), 'game-sky') as ShaderMaterial;

    // Two pieces of one material, and a piece of several: each material is joined once
    scene.add(new THREE.Mesh(new THREE.BufferGeometry(), [solid, glass]));

    await frame();
    await frame();

    expect(solid.customProgramCacheKey().split(METER_PATCH)).toHaveSize(2);
    // Its own shader, as three.js builds it, with the exposure the display has; one that is not lit so stays as it is
    const built = (fragmentShader: string) => {
      const shader = { uniforms: {} as Record<string, unknown>, vertexShader: '', fragmentShader };
      solid.onBeforeCompile(shader as never, null as never);
      return shader;
    };
    const lit = built(THREE.ShaderLib.standard.fragmentShader);
    expect(lit.fragmentShader).toContain('gameMeterDirect +=');
    expect(lit.uniforms['gameMeterExposure']).toBe(exposed);
    expect(built('void main() {}')).toEqual({ uniforms: {}, vertexShader: '', fragmentShader: 'void main() {}' });
    expect(cut.customProgramCacheKey()).not.toContain(METER_PATCH);
    expect(sky.fragmentShader).toContain('gl_FragColor.a = 4.0');
    for (const over of [glass, smoke]) expect([over.blending, over.blendSrcAlpha, over.blendDstAlpha]).toEqual([THREE.CustomBlending, THREE.ZeroFactor, THREE.OneMinusSrcAlphaFactor]);
    // What only adds its own leaves it
    expect([glow.blending, glow.blendSrcAlpha, glow.blendDstAlpha]).toEqual([THREE.CustomBlending, THREE.ZeroFactor, THREE.OneFactor]);
    expect([glass.blendSrc, glass.blendDst, smoke.blendSrc, glow.blendDst]).toEqual([THREE.SrcAlphaFactor, THREE.OneMinusSrcAlphaFactor, THREE.OneFactor, THREE.OneFactor]);
    expect(tint.blending).toBe(THREE.MultiplyBlending);
    meter.dispose();
  });

  it('writes the light in the shader three.js makes of a lit piece, each of its materials once, and leaves one it does not know', async () => {
    const { THREE, exposed, scene, meter, frame } = await metering(filled({ now: 10 }));
    const [shared, other] = [new THREE.MeshStandardMaterial(), new THREE.MeshStandardMaterial()];
    scene.add(new THREE.Mesh(new THREE.BufferGeometry(), [shared, other]), new THREE.Mesh(new THREE.BufferGeometry(), shared));
    await frame();

    const compiled = (material: Material, fragmentShader: string) => {
      const shader = { uniforms: {} as Record<string, unknown>, vertexShader: '', fragmentShader };
      material.onBeforeCompile(shader as never, null as never);
      return shader;
    };
    for (const material of [shared, other]) {
      const shader = compiled(material, THREE.ShaderLib.standard.fragmentShader);
      expect(shader.uniforms['gameMeterExposure']).toBe(exposed);
      expect(shader.fragmentShader.match(/gl_FragColor\.a =/g)).withContext('once').toHaveSize(1);
    }
    const unknown = compiled(shared, 'void main() {}');
    expect([unknown.fragmentShader, unknown.uniforms]).toEqual(['void main() {}', {}]);
    meter.dispose();
  });

  it('measures the light on a surface, not its color, where the browser can draw WebGL', async () => {
    if (!webgl) { pending('This browser has no WebGL.'); return; }
    const THREE = await import('three');
    const renderer = new THREE.WebGLRenderer({ canvas: document.createElement('canvas') });
    try {
      let error = '';
      renderer.debug.onShaderError = (gl, program, vertex, fragment) => { error += `${gl.getShaderInfoLog(vertex)} ${gl.getShaderInfoLog(fragment)}`; };
      if (!renderer.extensions.has('EXT_color_buffer_float')) { pending('This browser cannot draw floats.'); return; }
      const lightOf = async (color: string) => {
        const frame = new THREE.WebGLRenderTarget(110, 70, { type: THREE.HalfFloatType });
        const scene = new THREE.Scene(), camera = new THREE.PerspectiveCamera();
        const wall = new THREE.Mesh(new THREE.PlaneGeometry(50, 50), new THREE.MeshStandardMaterial({ color, roughness: 1, metalness: 0 }));
        wall.position.z = -5;
        // A light of pi gives a surface facing it 1, as the game counts it
        const sun = new THREE.DirectionalLight('white', Math.PI);
        sun.position.set(0, 0, 1);
        scene.add(wall, sun);
        const meter = gameMeter(THREE, renderer, frame.texture, { value: 0.5 }, EXPOSURE_RANGE_EV);
        meter.look(scene, camera);
        renderer.setRenderTarget(frame);
        renderer.render(scene, camera);
        const steps = new Uint8Array(METER_SIZE[0] * METER_SIZE[1] * 4);
        meter.measure();
        renderer.readRenderTargetPixels(meter.target, 0, 0, ...METER_SIZE, steps);
        meter.dispose();
        frame.dispose();
        return tileLights(steps, METER_SIZE[0] * 4)[38];
      };

      const [white, black] = [await lightOf('white'), await lightOf('black')];

      expect(error).toBe('');
      // 1 x (1 - 0.04) x (1 - 1/3) x half the exposure's light, and the highlight's little
      expect(white).toBeGreaterThan(0.25);
      expect(white).toBeLessThan(0.45);
      expect(black).toBeCloseTo(white, 1);
    } finally {
      renderer.forceContextLoss();
      renderer.dispose();
    }
  });
});
