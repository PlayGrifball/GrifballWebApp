import * as THREE from 'three';
import { webgl } from '@shared/testing/spartanModels';
import { effectMaskOf, gameEffectMask, maskedFragment, MaskRenderer } from './gameEffectMask';

const VERTEX = 'void main() { gl_Position = vec4(position.xy, 0.0, 1.0); }';
/** An effect that fills the view with one color. */
const effect = (name: string, color: [number, number, number, number]) => {
  const material = new THREE.ShaderMaterial({ vertexShader: VERTEX, fragmentShader: 'uniform vec4 color; void main() { gl_FragColor = color; }', uniforms: { color: { value: new THREE.Vector4(...color) } }, transparent: true });
  const mesh = new THREE.Mesh(new THREE.PlaneGeometry(2, 2), material);
  mesh.name = name;
  return mesh;
};
const court = (...parts: THREE.Object3D[]) => {
  const group = new THREE.Group();
  group.add(...parts);
  return group;
};

describe('gameEffectMask', () => {
  it('knows each effect\'s numbers by its name, and nothing else of the court', () => {
    expect(effectMaskOf('game-stream-0-1')).toEqual(jasmine.objectContaining({ strength: 5, byAlpha: 1 }));
    // As gameEffects.ts names its meshes
    expect(effectMaskOf('game-effect-splashes-5')).toEqual(jasmine.objectContaining({ strength: 2, byAlpha: 1 }));
    expect(effectMaskOf('game-effect-birds-11')).toEqual(jasmine.objectContaining({ strength: 2, byAlpha: 1 }));
    expect(effectMaskOf('game-effect-steamFalling-0')).toEqual(jasmine.objectContaining({ strength: 2, byAlpha: 0.25 }));
    expect([effectMaskOf('game-beam-ball')!.byAlpha, effectMaskOf('game-beam-ballLayer')!.byAlpha]).toEqual([1, 0.25]);
    expect(effectMaskOf('256x4x256')).toBeNull();
    expect(gameEffectMask(THREE, null as never, court(new THREE.Mesh(), effect('floor', [1, 1, 1, 1])), new THREE.DepthTexture(1, 1), { value: 1 })).toBeNull();
  });

  it('draws the effects where they are into a picture as big as the frame, leaving its depth and the renderer as they were', () => {
    const calls: unknown[] = [];
    let current: unknown = 'the frame';
    const renderer: MaskRenderer = {
      autoClear: true, getRenderTarget: () => current,
      setRenderTarget: target => { current = target; },
      clear: (...what) => { calls.push(what); },
      render(scene) { calls.push([scene.name, scene.children.length, this.autoClear, (current as THREE.WebGLRenderTarget).width]); },
    };
    const stream = effect('game-stream-0-0', [1, 1, 1, 1]), depth = new THREE.DepthTexture(1, 1), exposure = { value: 0.5 };
    stream.position.set(1, 2, 3);
    const root = court(stream, new THREE.Mesh());
    const mask = gameEffectMask(THREE, renderer, root, depth, exposure)!;

    mask.resize(64, 32);
    const remade = jasmine.createSpy('dispose');
    mask.texture.renderTarget!.addEventListener('dispose', remade);
    mask.resize(64, 32);
    expect(remade).withContext('the same size again').not.toHaveBeenCalled();
    root.updateMatrixWorld(true);
    mask.draw(new THREE.Camera());

    expect(calls).toEqual([[true, false, false], ['game-effect-mask', 1, false, 64]]);
    expect([current, renderer.autoClear]).toEqual(['the frame', true]);
    const stand = mask.scene.children[0] as THREE.Mesh<THREE.BufferGeometry, THREE.ShaderMaterial>;
    expect(stand.matrixWorld.elements.slice(12, 15)).toEqual([1, 2, 3]);
    expect(stand.geometry).toBe(stream.geometry);
    // It moves with the effect's own uniforms
    expect(stand.material.uniforms['color']).toBe(stream.material.uniforms['color']);
    expect(stand.material.uniforms['maskExposure']).toBe(exposure);
    const freed = jasmine.createSpy('dispose'), depthFreed = jasmine.createSpy('depth');
    stand.material.addEventListener('dispose', freed);
    depth.addEventListener('dispose', depthFreed);
    mask.dispose();
    expect(freed).toHaveBeenCalledTimes(1);
    // The depth is the frame's
    expect(depthFreed).not.toHaveBeenCalled();
  });

  it('masks an effect that says by itself whether it is in the view only when it is, and any other always', () => {
    const beam = effect('game-beam-column', [1, 1, 1, 1]), told = jasmine.createSpy('told').and.returnValue(false);
    beam.intersectsFrustum = told;
    const renderer = { autoClear: true, getRenderTarget: () => null, setRenderTarget: () => undefined, clear: () => undefined, render: () => undefined } as MaskRenderer;
    const mask = gameEffectMask(THREE, renderer, court(beam, effect('game-stream-0-0', [1, 1, 1, 1])), new THREE.DepthTexture(1, 1), { value: 1 })!;
    const [masked, other] = mask.scene.children, frustum = new THREE.Frustum();

    expect([masked.frustumCulled, other.frustumCulled]).toEqual([true, false]);
    expect(masked.intersectsFrustum(frustum)).toBeFalse();
    expect(told).toHaveBeenCalledOnceWith(frustum);
    mask.dispose();
  });

  it('ends the effect\'s shader in the game\'s formula, where the browser can draw WebGL', () => {
    expect(maskedFragment('void main() { gl_FragColor = vec4(1.0); }')).toContain('maskNumbers.x, 0.0, 1.0');
    if (!webgl) { pending('This browser has no WebGL.'); return; }
    const renderer = new THREE.WebGLRenderer({ canvas: document.createElement('canvas') });
    // Brightness 0.8 at half the exposure, alpha 0.5: (0.4 + (0.2 - 0.4) x 0.25) x 2 = 0.7, over the ball's (0.1 x 0.5) x 2
    const haze = effect('game-beam-haze', [0.8, 0.8, 0.8, 0.5]), ball = effect('game-beam-ball', [0.2, 0.2, 0.2, 0.5]);
    const depth = new THREE.DepthTexture(4, 4), frame = new THREE.WebGLRenderTarget(4, 4, { depthTexture: depth });
    renderer.setRenderTarget(frame);
    renderer.clear();
    const mask = gameEffectMask(THREE, renderer, court(haze, ball), depth, { value: 0.5 })!;
    mask.resize(4, 4);
    mask.draw(new THREE.Camera());
    const read = new THREE.WebGLRenderTarget(4, 4), pixel = new Uint8Array(4);
    const look = new THREE.Mesh(new THREE.PlaneGeometry(2, 2), new THREE.ShaderMaterial({ vertexShader: VERTEX, fragmentShader: 'uniform sampler2D map; void main() { gl_FragColor = texelFetch(map, ivec2(gl_FragCoord.xy), 0); }', uniforms: { map: { value: mask.texture } } }));
    renderer.setRenderTarget(read);
    renderer.render(look, new THREE.Camera());
    renderer.readRenderTargetPixels(read, 1, 1, 1, 1, pixel);

    expect(Math.abs(pixel[0] - 0.7 * 255)).toBeLessThan(3);
    for (const thing of [mask, frame, read, depth]) thing.dispose();
    renderer.forceContextLoss();
    renderer.dispose();
  });
});
