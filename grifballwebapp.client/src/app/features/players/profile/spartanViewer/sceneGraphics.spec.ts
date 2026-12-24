import { skipHeavyGraphics, webgl } from '@shared/testing/spartanModels';
import { gpuName, webglGraphics } from './sceneGraphics';

describe('webglGraphics', () => {
  it('draws with WebGL at up to twice the screen\'s pixels, toned and lit as the renders are, and gives it all back', async () => {
    if (!webgl) { pending('This browser has no WebGL.'); return; }
    await skipHeavyGraphics();
    const THREE = await import('three');
    const { RoomEnvironment } = await import('three/examples/jsm/environments/RoomEnvironment.js');
    const room = spyOn(RoomEnvironment.prototype, 'dispose').and.callThrough();
    const lit = THREE.PMREMGenerator.prototype.fromScene as jasmine.Spy;
    const canvas = document.createElement('canvas');

    const graphics = await webglGraphics(THREE, canvas);
    const gl = canvas.getContext('webgl2')!;
    const renderer = graphics.renderer as InstanceType<typeof THREE.WebGLRenderer>;
    graphics.renderer.setSize(200, 100, false);

    const ratio = Math.min(window.devicePixelRatio, 2);
    expect(renderer).toEqual(jasmine.any(THREE.WebGLRenderer));
    expect(renderer.getPixelRatio()).toBe(ratio);
    expect([canvas.width, canvas.height]).toEqual([Math.floor(200 * ratio), Math.floor(100 * ratio)]);
    expect(renderer.toneMapping).toBe(THREE.NeutralToneMapping);
    // Lit by a room's reflections, the room freed once they are worked out
    expect(lit).toHaveBeenCalledOnceWith(jasmine.any(RoomEnvironment), 0.04);
    expect(graphics.environment).toBe(lit.calls.mostRecent().returnValue.texture);
    expect(room).toHaveBeenCalledTimes(1);
    // Textures seen at a slant are drawn with as many samples as the GPU allows
    expect(graphics.anisotropy).toBe(renderer.capabilities.getMaxAnisotropy());
    // The GPU, for the logs: its name as the browser gives it, and its largest texture
    expect(graphics.gpu.name).toEqual(jasmine.any(String));
    expect(graphics.gpu.maxTextureSize).toBe(renderer.capabilities.maxTextureSize);

    // A sky's light from all round, worked out as the room's is (sharp, from near to far round the court), freed on its own
    const sky = new THREE.Scene();
    const skyLight = graphics.environmentOf!(sky);
    expect(lit).toHaveBeenCalledWith(sky, 0, 0.1, 1000);
    const made = lit.calls.mostRecent().returnValue as InstanceType<typeof THREE.WebGLCubeRenderTarget>;
    expect(skyLight.texture).toBe(made.texture);
    const freed = spyOn(made, 'dispose').and.callThrough();
    skyLight.dispose();
    expect(freed).toHaveBeenCalledTimes(1);

    // A court's surroundings, drawn from a place in it with what stands between its near and far, freed on its own too
    const court = new THREE.Scene();
    const mirrored = graphics.environmentOf!(court, { position: [1, 2, 3], near: 0.2, far: 500 });
    expect(lit).toHaveBeenCalledWith(court, 0, 0.2, 500, { position: new THREE.Vector3(1, 2, 3) });
    const surroundings = lit.calls.mostRecent().returnValue as InstanceType<typeof THREE.WebGLCubeRenderTarget>;
    expect(mirrored.texture).toBe(surroundings.texture);
    expect(surroundings).not.toBe(made);
    mirrored.dispose();

    // Or drawn the way the view says, with the renderer
    const own = { texture: new THREE.Texture(), dispose: () => undefined };
    const drawnBy = jasmine.createSpy('drawnBy').and.returnValue(own);
    const view = { position: [1, 2, 3], near: 0.2, far: 500, drawnBy } as const;
    lit.calls.reset();
    expect(graphics.environmentOf!(court, view)).toBe(own);
    expect(drawnBy).toHaveBeenCalledOnceWith(THREE, renderer, court, view);
    expect(lit).not.toHaveBeenCalled();

    graphics.dispose();

    expect(gl.isContextLost()).toBeTrue();
  });
});

describe('webglGraphics without a graphics card', () => {
  it('asks for a depth that is turned round only when told to', async () => {
    const real = await import('three');
    const asked: unknown[] = [];
    const environment = { texture: new real.Texture(), dispose: jasmine.createSpy('environment') };
    const THREE = {
      ...real,
      WebGLRenderer: class {
        readonly capabilities = { getMaxAnisotropy: () => 4, maxTextureSize: 2048 };
        constructor(options: { reversedDepthBuffer: boolean }) { asked.push(options.reversedDepthBuffer); }
        setPixelRatio(): void { /* not looked at here */ }
        getContext() { return { RENDERER: 1, getExtension: () => null, getParameter: () => 'a card' }; }
        forceContextLoss(): void { asked.push('lost'); }
        dispose(): void { asked.push('disposed'); }
      },
      PMREMGenerator: class { fromScene() { return environment; } dispose(): void { /* nothing held */ } },
    } as unknown as typeof real;

    const plain = await webglGraphics(THREE, document.createElement('canvas'));
    const turned = await webglGraphics(THREE, document.createElement('canvas'), true);

    expect(asked).toEqual([false, true]);
    expect([plain.anisotropy, plain.gpu, plain.environment]).toEqual([4, { name: 'a card', maxTextureSize: 2048 }, environment.texture]);
    turned.dispose();
    expect(asked.slice(2)).toEqual(['lost', 'disposed']);
    expect(environment.dispose).toHaveBeenCalledTimes(1);
  });
});

describe('gpuName', () => {
  const RENDERER = 0x1f01;
  const UNMASKED = 0x9246;
  const context = (extension: boolean, names: Record<number, unknown>) => ({
    RENDERER,
    getExtension: (name: string) => (extension && name === 'WEBGL_debug_renderer_info' ? { UNMASKED_RENDERER_WEBGL: UNMASKED } : null),
    getParameter: (parameter: number) => names[parameter],
  }) as unknown as Parameters<typeof gpuName>[0];

  it('gives the real name where the browser allows it, else its generic one, and null for none', () => {
    expect(gpuName(context(true, { [UNMASKED]: 'ANGLE (Apple, Apple A15 GPU)', [RENDERER]: 'WebKit WebGL' }))).toBe('ANGLE (Apple, Apple A15 GPU)');
    expect(gpuName(context(false, { [RENDERER]: 'WebKit WebGL' }))).toBe('WebKit WebGL');
    expect(gpuName(context(true, { [UNMASKED]: '' }))).toBeNull();
    expect(gpuName(context(false, {}))).toBeNull();
  });
});
