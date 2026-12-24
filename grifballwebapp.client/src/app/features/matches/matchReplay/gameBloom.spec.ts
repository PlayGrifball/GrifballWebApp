import type { ShaderMaterial, Texture, WebGLRenderTarget } from 'three';
import { webgl } from '@shared/testing/spartanModels';
import { BLOOM_HEIGHTS, bloomSizes, BLUR_OFFSETS, BLUR_WEIGHTS, canBloom, gameBloom, LEVEL_BLOOM } from './gameBloom';

describe('gameBloom', () => {
  /** A renderer that keeps each draw: which of the bloom's passes, what it read and where it went. */
  const recording = () => {
    let current: WebGLRenderTarget | null = null;
    const drawn: { material: ShaderMaterial, picture: Texture, to: WebGLRenderTarget | null, step: number[] }[] = [];
    return {
      drawn,
      setRenderTarget: (target: unknown) => { current = target as WebGLRenderTarget | null; },
      render: (scene: unknown) => {
        const { material } = (scene as { children: { material: ShaderMaterial }[] }).children[0];
        drawn.push({ material, picture: material.uniforms['picture'].value, to: current, step: material.uniforms['step1'].value.toArray() });
      },
    };
  };

  it('has the level\'s own settings and the game\'s sizes and blur', () => {
    expect(LEVEL_BLOOM).toEqual({ highlight: 0.1, threshold: 1, inherent: 0, intensity: 0.5, layers: [0.3, 0.5, 0.4], tint: [1, 1, 1], maximum: 64 });
    expect(bloomSizes(16 / 9)).toEqual([[640, 360], [320, 180], [80, 45], [20, 11]]);
    // A blur adds no light: the middle once, the rest on both sides
    expect(2 * BLUR_WEIGHTS.reduce((sum: number, weight) => sum + weight, 0) - BLUR_WEIGHTS[0]).toBeCloseTo(1, 6);
    expect(BLUR_OFFSETS).toHaveSize(BLUR_WEIGHTS.length);
  });

  it('keeps the pictures\' heights on a canvas of another shape, so the light spreads round, and never without a pixel', () => {
    expect(bloomSizes(1)).toEqual(BLOOM_HEIGHTS.map(height => [height, height]));
    expect(bloomSizes(0).map(([width]) => width)).toEqual([1, 1, 1, 1]);
  });

  it('needs a renderer that draws half floats', () => {
    const having = (...names: string[]) => ({ extensions: { has: (name: string) => names.includes(name) } });
    expect(canBloom(having('EXT_color_buffer_float'))).toBeTrue();
    expect(canBloom(having('EXT_color_buffer_half_float'))).toBeTrue();
    expect(canBloom(having())).toBeFalse();
    expect(canBloom({})).toBeFalse();
  });

  it('goes from the frame down the four pictures, each blurred both ways, and blurs their sum', async () => {
    const THREE = await import('three');
    const renderer = recording();
    const frame = new THREE.Texture();
    const exposure = { value: 0.5 };
    const bloom = gameBloom(THREE, renderer, frame, exposure);
    const { reduce, blur, bright, smaller, merge } = bloom.passes;
    const [reduced, large, medium, small] = bloom.targets;

    bloom.draw(1920, 1080);

    expect(renderer.drawn.map(d => d.material)).toEqual([reduce, blur, blur, bright, blur, blur, smaller, blur, blur, smaller, blur, blur, merge, blur, blur]);
    // Each reads what the one before it drew
    expect(renderer.drawn[0].picture).toBe(frame);
    renderer.drawn.slice(1).forEach((d, i) => {
      if (d.material !== merge) expect(d.picture).withContext(`draw ${i + 1}`).toBe(renderer.drawn[i].to!.texture);
      expect(d.picture).withContext(`draw ${i + 1}`).not.toBe(d.to!.texture);
    });
    expect(renderer.drawn[12].picture).toBe(large[0].texture);
    expect([merge.uniforms['medium'].value, merge.uniforms['small'].value]).toEqual([medium[0].texture, small[0].texture]);
    // The sun's rays are in the sum where the frame has them
    const rays = new THREE.Texture();
    expect([merge.uniforms['rays'].value, merge.uniforms['raysOn'].value]).toEqual([null, 0]);
    bloom.draw(1920, 1080, rays);
    expect([merge.uniforms['rays'].value, merge.uniforms['raysOn'].value]).toEqual([rays, 1]);
    expect(renderer.drawn[14].to!.texture).toBe(bloom.texture);
    expect([reduced, large, medium, small].map(([t]) => [t.width, t.height])).toEqual(bloomSizes(16 / 9));
    // The steps are a texel of what is read; the frame's a pixel of 1080 lines, however large the canvas
    expect(renderer.drawn.slice(0, 7).map(d => d.step)).toEqual([[1 / 1920, 1 / 1080], [1 / 640, 0], [0, 1 / 360], [0, 0], [1 / 320, 0], [0, 1 / 180], [1 / 320, 1 / 180]]);
    // The camera's exposure is the display pass's own uniform, and the weights carry the intensity
    expect(reduce.uniforms['exposure']).toBe(exposure);
    expect(merge.uniforms['layers'].value.toArray()).toEqual([0.15, 0.25, 0.2]);
    bloom.dispose();
  });

  it('makes its pictures anew only when the canvas\'s shape changes, and lets go of all it made', async () => {
    const THREE = await import('three');
    const bloom = gameBloom(THREE, recording(), new THREE.Texture(), { value: 1 });
    bloom.draw(1280, 720);
    const freed = jasmine.createSpy('dispose');
    for (const target of bloom.targets.flat()) target.addEventListener('dispose', freed);

    bloom.draw(1920, 1080);
    expect(freed).not.toHaveBeenCalled();
    bloom.draw(1080, 1080);
    expect(freed).toHaveBeenCalledTimes(8);

    freed.calls.reset();
    for (const material of Object.values(bloom.passes)) material.addEventListener('dispose', freed);
    bloom.dispose();
    expect(freed).toHaveBeenCalledTimes(8 + 5);
  });

  describe('drawn, where the browser can draw into half floats', () => {
    /** The bloom of a frame of one color outside a square of another (its half-width a share of the picture), read at some places. */
    const bloomOf = async (inside: number, half: number, exposure: number, places: [number, number][], broken = false) => {
      const THREE = await import('three');
      const renderer = new THREE.WebGLRenderer({ canvas: document.createElement('canvas') });
      try {
        if (!canBloom(renderer)) return null;
        let error = '';
        renderer.debug.onShaderError = (gl, program, vertex, fragment) => { error += `${gl.getShaderInfoLog(vertex)} ${gl.getShaderInfoLog(fragment)}`; };
        const [width, height] = [320, 180];
        const data = new Float32Array(width * height * 4);
        for (let y = 0; y < height; y++) {
          for (let x = 0; x < width; x++) {
            const lit = Math.abs(x - 159.5) < half * width && Math.abs(y - 89.5) < half * height;
            data.set([lit ? inside : 0, lit ? inside / 2 : 0, 0, 1], (y * width + x) * 4);
          }
        }
        if (broken) data[0] = NaN;
        const frame = new THREE.DataTexture(data, width, height, THREE.RGBAFormat, THREE.FloatType);
        frame.needsUpdate = true;
        const bloom = gameBloom(THREE, renderer, frame, { value: exposure });
        bloom.draw(1920, 1080);
        expect(error).toBe('');
        // The sum's picture, as it was drawn last
        const last = bloom.targets[1][1];
        const read = places.map(([x, y]) => {
          const pixel = new Uint16Array(4);
          renderer.readRenderTargetPixels(last, x, y, 1, 1, pixel);
          return [...pixel].slice(0, 3).map(v => THREE.DataUtils.fromHalfFloat(v));
        });
        bloom.dispose();
        return read;
      } finally {
        renderer.forceContextLoss();
        renderer.dispose();
      }
    };

    it('adds the level\'s share of what is brighter than 1 after the exposure, in its color', async () => {
      if (!webgl) { pending('This browser has no WebGL.'); return; }
      const read = await bloomOf(8, 1, 0.5, [[160, 90]]);
      if (!read) { pending('This browser cannot draw half floats.'); return; }

      // 8 at half exposure is 4: 0.1 x (4 - 1) / 4 of the color, times 0.5 x (0.3 + 0.5 + 0.4)
      const share = 0.075 * 0.6;
      expect(read[0][0]).toBeCloseTo(4 * share, 2);
      expect(read[0][1]).toBeCloseTo(2 * share, 2);
      expect(read[0][2]).toBe(0);
    });

    it('spreads it past the edge, less the farther, and has none for a frame at or under 1, or a broken pixel', async () => {
      if (!webgl) { pending('This browser has no WebGL.'); return; }
      const read = await bloomOf(8, 0.2, 1, [[160, 90], [230, 90], [300, 90]]);
      if (!read) { pending('This browser cannot draw half floats.'); return; }

      expect(read[0][0]).toBeGreaterThan(read[1][0]);
      expect(read[1][0]).toBeGreaterThan(read[2][0]);
      expect(read[1][0]).toBeGreaterThan(0.01);
      const [plain] = (await bloomOf(1, 1, 1, [[160, 90]]))!;
      const [spoilt] = (await bloomOf(1, 1, 1, [[2, 2]], true))!;
      for (const v of [...plain, ...spoilt]) expect(v).toBeLessThan(0.001);
    });
  });
});
