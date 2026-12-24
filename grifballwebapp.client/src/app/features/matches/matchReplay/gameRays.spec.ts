import { webgl } from '@shared/testing/spartanModels';
import { canBloom } from './gameBloom';
import { gameRays, LEVEL_RAYS, RAYS_HEIGHT, RAYS_KEPT, RAYS_MASK, RAYS_STRENGTH, raySamples, raysFrom } from './gameRays';

describe('gameRays', () => {
  /** A camera at the scene's middle, looking down its z axis (at -z). */
  const looking = async () => {
    const THREE = await import('three');
    const camera = new THREE.PerspectiveCamera(60, 16 / 9, 0.2, 5000);
    camera.updateMatrixWorld(true);
    return { THREE, camera };
  };

  it('has the level\'s own settings, and counts samples down to 1/256', () => {
    expect(LEVEL_RAYS).toEqual({ saturation: 0.3, timeVariation: 0.1, decayRate: 0.24, maximumDistance: 1000, sampleDensity: 4, minimumCasterDistance: 300 });
    expect(RAYS_KEPT).toBeCloseTo(0.76, 6);
    expect([raySamples(0.24), raySamples(RAYS_KEPT), raySamples(0.99), raySamples(1)]).toEqual([3, 20, 64, 64]);
    expect(RAYS_MASK).toHaveSize(128);
    expect(RAYS_MASK.every(v => v >= 0 && v <= 1)).toBeTrue();
  });

  it('finds the sun on the picture, how squarely it is faced, and the depth 300 units away', async () => {
    const { THREE, camera } = await looking();
    const ahead = raysFrom(new THREE.Vector3(0, 0, -1), camera, false)!;
    expect([ahead.x, ahead.y, ahead.facing]).toEqual([0.5, 0.5, 1]);
    // Up and to the right: above the middle, its height counted downward
    const aside = raysFrom(new THREE.Vector3(0.3, 0.6, -1).normalize(), camera, false)!;
    const there = new THREE.Vector3(0.3, 0.6, -1).project(camera);
    expect(aside.x).toBeCloseTo((there.x + 1) / 2, 6);
    expect(aside.y).toBeCloseTo((1 - there.y) / 2, 6);
    expect(aside.facing).toBeCloseTo(1 / Math.hypot(0.3, 0.6, 1), 6);
    const edge = new THREE.Vector3(0, 0, -300 * 3.048).project(camera).z;
    expect(ahead.edge).toBeCloseTo((edge + 1) / 2, 9);
    expect(raysFrom(new THREE.Vector3(0, 0, -1), camera, true)!.edge).toBeCloseTo(edge, 9);
  });

  it('still has the sky and what is kept inside the far plane as far for a camera that does not see 300 units', async () => {
    const { THREE } = await looking();
    const camera = new THREE.PerspectiveCamera(45, 16 / 9, 0.2, 700), sun = new THREE.Vector3(0, 0, -1);
    camera.updateMatrixWorld(true);
    const { edge } = raysFrom(sun, camera, false)!;
    // gameFar.ts gives what is `w` meters away the depth 1 - 0.2 / w in clip space
    const kept = (w: number) => (1 - 0.2 / w + 1) / 2;
    expect(edge).toBeLessThan(1);
    expect(edge).toBeGreaterThan(kept(900));
    expect(edge).toBeLessThan(kept(930));
    expect(edge).toBeGreaterThan((new THREE.Vector3(0, 0, -400).project(camera).z + 1) / 2);
    // Reversed, far is 0 and what is kept has 0.1 / w
    const p = camera.projectionMatrix.elements;
    p[10] = 0.2 / (700 - 0.2);
    p[14] = 700 * p[10];
    const turned = raysFrom(sun, camera, true)!.edge;
    expect(turned).toBeGreaterThan(0.1 / 930);
    expect(turned).toBeLessThan(0.1 / 900);
  });

  it('draws nothing with the sun behind the camera, and two small pictures with it ahead', async () => {
    const { THREE, camera } = await looking();
    const drawn: unknown[] = [];
    let current: unknown = null;
    const renderer = { setRenderTarget: (target: unknown) => { current = target; }, render: () => { drawn.push(current); } };
    const behind = gameRays(THREE, renderer, new THREE.Texture(), new THREE.Texture(), { value: 1 }, new THREE.Vector3(0, 0.5, 1).normalize());
    expect(behind.draw(camera, 16 / 9)).toBeNull();
    expect(drawn).toEqual([]);
    // The passes drawn once ahead have no camera: their shaders are made, and nothing is added
    expect(behind.draw(null, 16 / 9)).toBeNull();
    expect(drawn).toHaveSize(2);
    expect(behind.passes.smear.uniforms['strength'].value).toBe(0);

    const ahead = gameRays(THREE, renderer, new THREE.Texture(), new THREE.Texture(), { value: 1 }, new THREE.Vector3(0, 0, -1));
    expect(ahead.draw(camera, 16 / 9)).toBe((current as unknown as { texture: InstanceType<typeof THREE.Texture> }).texture);
    expect(drawn.slice(2).map(target => [(target as { width: number }).width, (target as { height: number }).height])).toEqual([[320, RAYS_HEIGHT], [320, RAYS_HEIGHT]]);
    expect(ahead.passes.smear.uniforms['strength'].value).toBeCloseTo(RAYS_STRENGTH, 9);
    const freed = jasmine.createSpy('dispose');
    for (const pass of Object.values(ahead.passes)) pass.addEventListener('dispose', freed);
    ahead.dispose();
    expect(freed).toHaveBeenCalledTimes(2);
    behind.dispose();
  });

  it('lays the sky\'s light on what is near below it, less the farther, and none of what is near itself', async () => {
    if (!webgl) { pending('This browser has no WebGL.'); return; }
    const { THREE, camera } = await looking();
    const renderer = new THREE.WebGLRenderer({ canvas: document.createElement('canvas') });
    try {
      if (!canBloom(renderer)) { pending('This browser cannot draw half floats.'); return; }
      let error = '';
      renderer.debug.onShaderError = (gl, program, vertex, fragment) => { error += `${gl.getShaderInfoLog(vertex)} ${gl.getShaderInfoLog(fragment)}`; };
      // The upper half is bright sky (the farthest depth), the lower a bright wall close by
      const [width, height] = [320, 180], frame = new Float32Array(width * height * 4).fill(1), depth = new Float32Array(width * height * 4);
      for (let i = 0; i < width * height; i++) depth[i * 4] = i >= width * height / 2 ? 1 : 0.5;
      const texture = (data: Float32Array<ArrayBuffer>) => Object.assign(new THREE.DataTexture(data, width, height, THREE.RGBAFormat, THREE.FloatType), { needsUpdate: true });
      // The sun above the picture's middle
      const rays = gameRays(THREE, renderer, texture(frame), texture(depth), { value: 0.5 }, new THREE.Vector3(0, 1, -1).normalize());
      expect(rays.draw(camera, 16 / 9)).not.toBeNull();
      expect(error).toBe('');
      const at = (y: number) => {
        const pixel = new Uint16Array(4);
        renderer.readRenderTargetPixels(renderer.getRenderTarget()!, 160, y, 1, 1, pixel);
        return THREE.DataUtils.fromHalfFloat(pixel[0]);
      };
      const full = 0.5 * RAYS_STRENGTH * Math.SQRT1_2;
      expect(at(150)).toBeCloseTo(full, 3);
      expect(at(80)).toBeLessThan(full);
      expect(at(80)).toBeGreaterThan(at(66));
      expect(at(66)).toBeGreaterThan(0);
      expect(at(2)).toBeLessThan(0.002);
      rays.dispose();
    } finally {
      renderer.forceContextLoss();
      renderer.dispose();
    }
  });
});
