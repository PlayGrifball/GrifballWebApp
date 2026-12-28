import { webgl } from '@shared/testing/spartanModels';
import { COMPOSITE, DISPLAY, EXPOSURE_RANGE_EV, GAME_EXPOSURE_EV, GAME_SHARPENING, gameDisplayPass, lutScale, readGameDisplay, SKY_EXPOSURE_OFFSET_EV } from './gameDisplay';
import { testDisplay } from './gameDisplay.testing';

describe('gameDisplay', () => {
  it('reads the grade table the render service bakes: its values little-endian, red fastest, and its settings', () => {
    const display = readGameDisplay({ display: testDisplay(2, 0x1234) })!;

    expect(display.size).toBe(2);
    expect(display.lut).toHaveSize(2 ** 3 * 3);
    expect([...new Set(display.lut)]).toEqual([0x1234]);
    expect([display.paperWhite, display.shoulder]).toEqual([200, [10, 50]]);
  });

  it('has no display transform for a file without a usable one', () => {
    const good = testDisplay();
    for (const display of [
      undefined, 'pq', { ...good, encoding: 'float32' }, { ...good, size: 3 }, { ...good, size: 1.5 }, { ...good, lut: 'not base64!' },
      { ...good, paperWhite: 0 }, { ...good, shoulder: [50, 10] }, { ...good, shoulder: [10] },
    ]) {
      expect(readGameDisplay({ display })).withContext(JSON.stringify(display)?.slice(0, 60) ?? 'undefined').toBeNull();
    }
    expect(readGameDisplay(null)).toBeNull();
  });

  it('keeps the game\'s exposure values in one place: the dws\'s range and sky offset, the camera\'s within it', () => {
    expect(EXPOSURE_RANGE_EV).toEqual([-1, 1]);
    expect(SKY_EXPOSURE_OFFSET_EV).toBe(0);
    // A Forge map's sky light holds the meter on the range's minimum
    expect(GAME_EXPOSURE_EV).toBe(-1);
    expect(GAME_EXPOSURE_EV).toBeGreaterThanOrEqual(EXPOSURE_RANGE_EV[0]);
    expect(GAME_EXPOSURE_EV).toBeLessThanOrEqual(EXPOSURE_RANGE_EV[1]);
    expect(lutScale(32)).toBe(31 / 32);
    // The game's constants, as its final pass has them: the shoulder's ln 2, PQ's m1, m2, c1, c2, c3
    for (const constant of ['1.44269502', '0.159301758', '78.84375', '0.8359375', '18.8515625', '18.6875']) expect(DISPLAY).toContain(constant);
  });

  /** A renderer that keeps where it draws, as WebGL's would, with a drawing buffer of 640 by 360. */
  const recording = () => {
    let current: unknown = null;
    const drawn: { target: unknown, scene: unknown }[] = [];
    return {
      drawn,
      setRenderTarget: (target: unknown) => { current = target; },
      getRenderTarget: () => current,
      getDrawingBufferSize: <T extends { set(x: number, y: number): T }>(size: T) => size.set(640, 360),
      render: (scene: unknown) => { drawn.push({ target: current, scene }); },
    };
  };

  it('draws the frame into its float target, the canvas\'s size, then that through the transform to where the frame was going', async () => {
    const THREE = await import('three');
    const renderer = recording();
    const pass = gameDisplayPass(THREE, renderer, readGameDisplay({ display: testDisplay() })!, 3);
    const scene = new THREE.Scene();

    pass.begin();
    renderer.render(scene);
    pass.end();

    expect(renderer.drawn.map(d => d.target)).toEqual([pass.target, null]);
    expect(renderer.drawn[0].scene).toBe(scene);
    expect([pass.target.width, pass.target.height, pass.target.texture.type]).toEqual([640, 360, THREE.HalfFloatType]);
    expect(renderer.getRenderTarget()).toBeNull();
    const uniforms = pass.material.uniforms;
    expect(uniforms['exposure'].value).toBe(8);
    expect([uniforms['t0'].value, uniforms['t1'].value, uniforms['paperWhite'].value, uniforms['lutScale'].value]).toEqual([10, 50, 200, 0.5]);
    expect(uniforms['scene'].value).toBe(pass.target.texture);
  });

  it('adds the game\'s bloom of the frame at its exposure where the renderer can draw it, and none where it cannot or is told so', async () => {
    const THREE = await import('three');
    const settings = readGameDisplay({ display: testDisplay() })!;
    const renderer = { ...recording(), extensions: { has: (name: string) => name === 'EXT_color_buffer_float' } };
    const pass = gameDisplayPass(THREE, renderer, settings, -1);

    pass.begin();
    pass.end();

    // Its draws come before the frame's own, which goes where the frame was going
    expect(renderer.drawn.length).toBeGreaterThan(1);
    expect(renderer.drawn[renderer.drawn.length - 1].target).toBeNull();
    expect(renderer.drawn.slice(0, -1).every(d => d.target !== null && d.target !== pass.target)).toBeTrue();
    expect(pass.material.defines).toEqual({ GAME_BLOOM: '' });
    expect(pass.material.uniforms['bloom'].value).toBe(pass.bloom!.texture);
    expect(pass.bloom!.passes.reduce.uniforms['exposure']).toBe(pass.material.uniforms['exposure']);
    const freed = jasmine.createSpy('dispose');
    pass.bloom!.passes.merge.addEventListener('dispose', freed);
    pass.dispose();
    expect(freed).toHaveBeenCalledTimes(1);

    for (const plain of [gameDisplayPass(THREE, recording(), settings), gameDisplayPass(THREE, renderer, settings, 0, null)]) {
      expect(plain.bloom).toBeNull();
      expect(plain.material.defines).toEqual({});
      plain.dispose();
    }
  });

  it('takes the exposure measured of what the camera sees when it is on and the renderer can read it, and the fixed one otherwise', async () => {
    const THREE = await import('three');
    const settings = readGameDisplay({ display: testDisplay() })!;
    const renderer = { ...recording(), readRenderTargetPixelsAsync: jasmine.createSpy('read').and.returnValue(new Promise(() => undefined)) };
    const pass = gameDisplayPass(THREE, renderer, settings, -1, null, true);
    const scene = new THREE.Scene(), camera = new THREE.PerspectiveCamera();

    pass.begin(scene, camera);
    pass.end();

    // The light's own picture is drawn after the frame, before the frame goes on
    expect(renderer.drawn.map(d => d.target)).toEqual([pass.meter!.target, null]);
    expect(pass.material.defines).toEqual({ GAME_METER: '' });
    // Nothing is read back while the card has other work to do
    renderer.drawn.length = 0;
    pass.begin();
    pass.end(undefined, false);
    expect(renderer.drawn.map(d => d.target)).toEqual([null]);
    expect(pass.material.uniforms['exposure'].value).toBe(0.5);
    pass.dispose();
    for (const plain of [gameDisplayPass(THREE, renderer, settings, -1, null, false), gameDisplayPass(THREE, recording(), settings, -1, null, true)]) {
      expect(plain.meter).toBeNull();
      plain.begin(scene, camera);
      expect(plain.material.uniforms['exposure'].value).toBe(0.5);
      plain.dispose();
    }
  });

  it('puts the sun\'s rays in the bloom where the sun is ahead of the camera and the frame\'s depth can be read', async () => {
    const THREE = await import('three');
    const settings = readGameDisplay({ display: testDisplay() })!;
    const renderer = { ...recording(), extensions: { has: () => true } };
    const camera = new THREE.PerspectiveCamera(60, 16 / 9, 0.2, 5000), ahead = new THREE.Vector3(0, 0, -1), scene = new THREE.Scene();
    camera.updateMatrixWorld(true);
    const pass = gameDisplayPass(THREE, renderer, settings, -1, undefined, false, true, ahead);
    const merge = pass.bloom!.passes.merge.uniforms;

    pass.begin(scene, camera);
    pass.end();
    expect(merge['rays'].value).toBeInstanceOf(THREE.Texture);
    expect(pass.rays!.passes.far.uniforms['depth'].value).toBe(pass.target.depthTexture);
    expect(pass.rays!.passes.far.uniforms['exposure']).toBe(pass.material.uniforms['exposure']);
    camera.lookAt(0, 0, 1);
    camera.updateMatrixWorld(true);
    pass.begin(scene, camera);
    pass.end();
    expect(merge['rays'].value).toBeNull();
    pass.dispose();
    // Without a depth to read, a bloom to be in or a sun there are none
    for (const [bloom, temporal, toward] of [[undefined, false, ahead], [null, true, ahead], [undefined, true, null]] as const) {
      const plain = gameDisplayPass(THREE, renderer, settings, -1, bloom, false, temporal, toward);
      expect(plain.rays).toBeNull();
      plain.dispose();
    }
  });

  it('draws one sample a pixel for the temporal antialiasing: graded, then smoothed, then to the screen, sharpened', async () => {
    const THREE = await import('three');
    const renderer = recording();
    const pass = gameDisplayPass(THREE, renderer, readGameDisplay({ display: testDisplay() })!, -1, null, false, true);
    const smoothed = new THREE.Texture();
    let graded: InstanceType<typeof THREE.Texture> | null = null;

    pass.begin();
    // What is drawn next reads a copy of the frame so far, and goes on in the frame
    const copy = pass.seen();
    expect(copy).not.toBe(pass.target.texture);
    expect(renderer.getRenderTarget()).toBe(pass.target);
    pass.end(picture => { graded = picture; return smoothed; });

    expect([pass.target.samples, pass.target.depthTexture !== null]).toEqual([0, true]);
    expect(renderer.drawn.map(d => (d.target as { texture?: unknown } | null)?.texture ?? null)).toEqual([copy, graded, null]);
    expect(pass.material.defines).toEqual({ GAME_TEMPORAL: '' });
    expect(pass.composite!.uniforms['resolved'].value).toBe(smoothed);
    expect(pass.composite!.uniforms['strength'].value).toBeCloseTo(0.6, 6);
    // Not smoothed (the court is not lit yet): the graded picture itself
    pass.begin();
    pass.end();
    expect(pass.composite!.uniforms['resolved'].value).toBe(graded);
    const freed = jasmine.createSpy('dispose');
    pass.composite!.addEventListener('dispose', freed);
    pass.dispose();
    expect(freed).toHaveBeenCalledTimes(1);
    // The game's strength is its setting's 60 of 100, and 0.28 of it for what is brighter
    expect(GAME_SHARPENING).toEqual({ strength: 0.6, brighter: 0.28 });
    expect(COMPOSITE).toContain('vec3(0.28)');

    const plain = gameDisplayPass(THREE, renderer, readGameDisplay({ display: testDisplay() })!);
    expect([plain.composite, plain.target.samples, plain.seen()]).toEqual([null, 4, plain.target.texture]);
    plain.dispose();
  });

  it('turns the picture toward a color as far as it is told to', async () => {
    const pass = gameDisplayPass(await import('three'), recording(), readGameDisplay({ display: testDisplay() })!);
    expect(pass.material.uniforms['wash'].value.w).toBe(0);
    pass.wash([0.6, 0.1, 0], 0.25);
    expect(pass.material.uniforms['wash'].value.toArray()).toEqual([0.6, 0.1, 0, 0.25]);
    expect(DISPLAY).toContain('wash.rgb, wash.a)');
    pass.dispose();
  });

  it('turns the table into floats the pass filters by hand (texel by texel, as the game\'s trilinear sampler), and lets go of all it made', async () => {
    const THREE = await import('three');
    const pass = gameDisplayPass(THREE, recording(), readGameDisplay({ display: testDisplay(2, 65535) })!);
    const lut = pass.material.uniforms['lut'].value as InstanceType<typeof THREE.Data3DTexture>;

    expect([lut.image.width, lut.image.height, lut.image.depth, lut.type, lut.minFilter]).toEqual([2, 2, 2, THREE.FloatType, THREE.NearestFilter]);
    expect((lut.image.data as Float32Array)[0]).toBe(1);
    // The frame as it is drawn: the camera's exposure is the sky's and the light bridges' own
    expect(pass.material.uniforms['exposure'].value).toBe(1);
    const freed = jasmine.createSpy('dispose');
    for (const thing of [pass.target, lut, pass.material]) thing.addEventListener('dispose', freed);
    pass.dispose();
    expect(freed).toHaveBeenCalledTimes(3);
  });

  it('compiles and draws, where the browser can draw WebGL', async () => {
    if (!webgl) { pending('This browser has no WebGL.'); return; }
    const THREE = await import('three');
    const renderer = new THREE.WebGLRenderer({ canvas: document.createElement('canvas') });
    let error = '';
    renderer.debug.onShaderError = (gl, program, vertex, fragment) => { error += `${gl.getShaderInfoLog(vertex)} ${gl.getShaderInfoLog(fragment)}`; };
    for (const temporal of [false, true]) {
      const pass = gameDisplayPass(THREE, renderer, readGameDisplay({ display: testDisplay(4) })!, 0, undefined, undefined, temporal);

      pass.begin();
      renderer.render(new THREE.Scene(), new THREE.PerspectiveCamera());
      pass.seen();
      pass.end();

      expect(error).toBe('');
      pass.dispose();
    }
    renderer.forceContextLoss();
    renderer.dispose();
  });
});
