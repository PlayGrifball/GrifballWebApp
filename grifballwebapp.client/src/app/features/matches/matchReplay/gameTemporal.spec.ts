import * as THREE from 'three';
import { webgl } from '@shared/testing/spartanModels';
import { reverseDepth } from './gameDepth';
import { gameTemporal, JITTER, Mover, MOVERS, TEMPORAL } from './gameTemporal';

/** A renderer that keeps where it draws. */
const recording = () => {
  let current: unknown = 'the frame\'s own';
  const drawn: unknown[] = [];
  return { drawn, setRenderTarget: (target: unknown) => { current = target; }, getRenderTarget: () => current, render: () => { drawn.push(current); } };
};
const camera = () => {
  const made = new THREE.PerspectiveCamera(49.1, 16 / 9, 0.2, 700);
  made.position.set(0, 4, 30);
  made.lookAt(0, 0, 0);
  return made;
};
const nobody: readonly (readonly [unknown, Mover])[] = [];
const mover = (x: number, yaw = 0): Mover => ({ position: { x, y: 0, z: 0 }, yaw });

describe('gameTemporal', () => {
  it('keeps the game\'s eight places in a pixel and its settings', () => {
    expect(JITTER).toHaveSize(8);
    expect(JITTER.every(([x, y]) => x > 0 && x < 1 && y > 0 && y < 1)).toBeTrue();
    expect(TEMPORAL).toEqual({ blend: 0.1, sharpness: 1.8, antiFlicker: 10, historyBias: 0.8, clipped: 30, depth: 0.02 });
  });

  it('draws each frame at another place in the pixel, and puts the camera back', () => {
    const smoothing = gameTemporal(THREE, recording(), new THREE.DepthTexture(1, 1), null), eye = camera();
    const straight = eye.projectionMatrix.clone(), back = eye.projectionMatrixInverse.clone();

    for (const [x, y] of JITTER) {
      smoothing.aside(eye, 640, 360);

      expect(eye.projectionMatrix.elements[8]).toBeCloseTo(2 * (x - 0.5) / 640, 7);
      expect(eye.projectionMatrix.elements[9]).toBeCloseTo(2 * (y - 0.5) / 360, 7);
      const there = new THREE.Matrix4().multiplyMatrices(eye.projectionMatrix, eye.projectionMatrixInverse);
      there.elements.forEach((v, i) => expect(v).toBeCloseTo(i % 5 === 0 ? 1 : 0, 5));
      smoothing.straighten(eye);
      expect(eye.projectionMatrix).toEqual(straight);
      expect(eye.projectionMatrixInverse).toEqual(back);
    }
    smoothing.dispose();
  });

  it('shows each frame with the one before it, and takes the first, a resized and a jumped one as they are', () => {
    const renderer = recording(), smoothing = gameTemporal(THREE, renderer, new THREE.DepthTexture(1, 1), null), eye = camera(), uniforms = smoothing.material.uniforms;
    const frame = new THREE.Texture();
    const step = (width = 640) => {
      smoothing.aside(eye, width, 360);
      smoothing.straighten(eye);
      return { shown: smoothing.resolve(frame, nobody), before: uniforms['before'].value as unknown, fresh: uniforms['fresh'].value as number };
    };

    const first = step(), second = step();

    expect([first.fresh, second.fresh]).toEqual([1, 0]);
    expect(second.before).toBe(first.shown);
    expect(second.shown).not.toBe(first.shown);
    expect(uniforms['frame'].value).toBe(frame);
    // The renderer goes on drawing where it drew
    expect(renderer.getRenderTarget()).toBe('the frame\'s own');
    expect(step(800).fresh).toBe(1);
    expect(step(800).fresh).toBe(0);
    eye.position.x += 0.5;
    expect(step(800).fresh).toBe(0);
    eye.position.x += 20;
    expect(step(800).fresh).toBe(1);
    eye.rotateY(1);
    expect(step(800).fresh).toBe(1);
    smoothing.dispose();
  });

  it('follows where each player was, and looks for the arms only when they are drawn', () => {
    const arms = new THREE.DepthTexture(1, 1), smoothing = gameTemporal(THREE, recording(), new THREE.DepthTexture(1, 1), arms), uniforms = smoothing.material.uniforms, frame = new THREE.Texture();
    const at = (name: string, i: number) => (uniforms[name].value as THREE.Vector4[])[i].toArray();

    smoothing.resolve(frame, [[1, mover(2, 0.5)]]);
    // Just come: from where they are
    expect(at('moversWas', 0)).toEqual([2, 0, 0, 0.5]);
    smoothing.resolve(frame, [[7, mover(9)], [1, mover(3, 0.6)]], true);

    expect(uniforms['movers'].value).toBe(2);
    expect([at('moversNow', 1), at('moversWas', 1)]).toEqual([[3, 0, 0, 0.6], [2, 0, 0, 0.5]]);
    expect([uniforms['arms'].value, uniforms['armsMap'].value]).toEqual([1, arms]);
    smoothing.resolve(frame, Array.from({ length: MOVERS + 3 }, (_, i) => [i, mover(i)] as const));
    expect([uniforms['movers'].value, uniforms['arms'].value]).toEqual([MOVERS, 0]);
    smoothing.dispose();
  });

  /** What is shown of frames of one level each, and how much each counted; `mask`: how much of the picture effects cover. */
  const drawn = (levels: readonly number[], mask: number | null = null, reversedDepthBuffer = false) => {
    const renderer = new THREE.WebGLRenderer({ canvas: document.createElement('canvas'), reversedDepthBuffer });
    let error = '';
    renderer.debug.onShaderError = (gl, program, vertex, fragment) => { error += `${gl.getShaderInfoLog(vertex)} ${gl.getShaderInfoLog(fragment)}`; };
    const pieces = new THREE.WebGLRenderTarget(8, 8, { depthTexture: new THREE.DepthTexture(8, 8) });
    renderer.setRenderTarget(pieces);
    renderer.clear();
    const cover = mask === null ? null : new THREE.DataTexture(new Float32Array(8 * 8 * 4).fill(mask), 8, 8, THREE.RGBAFormat, THREE.FloatType);
    if (cover) cover.needsUpdate = true;
    const smoothing = gameTemporal(THREE, renderer, pieces.depthTexture!, null, cover), eye = camera();
    reverseDepth(eye, renderer.capabilities.reversedDepthBuffer);
    const read = new THREE.WebGLRenderTarget(8, 8, { depthBuffer: false });
    const look = new THREE.ShaderMaterial({ fragmentShader: 'uniform sampler2D map; void main() { gl_FragColor = texelFetch(map, ivec2(gl_FragCoord.xy), 0); }', vertexShader: 'void main() { gl_Position = vec4(position.xy, 0.0, 1.0); }', uniforms: { map: { value: null } }, blending: THREE.NoBlending });
    const quad = new THREE.Mesh(new THREE.PlaneGeometry(2, 2), look);
    const step = (level: number) => {
      const frame = new THREE.DataTexture(new Float32Array(8 * 8 * 4).fill(level), 8, 8, THREE.RGBAFormat, THREE.FloatType);
      frame.needsUpdate = true;
      smoothing.aside(eye, 8, 8);
      smoothing.straighten(eye);
      look.uniforms['map'].value = smoothing.resolve(frame, nobody);
      renderer.setRenderTarget(read);
      renderer.render(quad, eye);
      const pixel = new Uint8Array(4);
      renderer.readRenderTargetPixels(read, 4, 4, 1, 1, pixel);
      frame.dispose();
      return [...pixel];
    };

    const shown = levels.map(step);
    expect(error).toBe('');
    for (const thing of [smoothing, pieces, read, look]) thing.dispose();
    renderer.forceContextLoss();
    renderer.dispose();
    return shown;
  };

  it('settles on a still picture frame by frame and shows a changed one at once, where the browser can draw WebGL', () => {
    if (!webgl) { pending('This browser has no WebGL.'); return; }
    const shown = drawn([...new Array<number>(12).fill(0.5), 0.1]), still = shown.slice(0, 12), changed = shown[12];

    for (const [r] of still) expect(Math.abs(r - 128)).toBeLessThan(2);
    // How much each frame counts: all of the first, a half, a third .. and never less than a tenth
    [255, 128, 85].forEach((counted, i) => expect(Math.abs(still[i][3] - counted)).toBeLessThan(3));
    expect(Math.abs(still[11][3] - 25.5)).toBeLessThan(2);
    expect(Math.abs(changed[0] - 25.5)).toBeLessThan(2);
    expect(changed[3]).toBe(255);
  });

  it('settles the same with the depth reversed, where the browser can draw WebGL', () => {
    if (!webgl) { pending('This browser has no WebGL.'); return; }
    [255, 128, 85].forEach((counted, i) => expect(Math.abs(drawn([0.5, 0.5, 0.5], null, true)[i][3] - counted)).toBeLessThan(3));
  });

  it('counts the new frame for more where effects cover the picture, where the browser can draw WebGL', () => {
    if (!webgl) { pending('This browser has no WebGL.'); return; }
    // Half covered: 0.1 + 0.9 x 0.5 from the second frame on
    drawn([0.5, 0.5, 0.5], 0.5).slice(1).forEach(([, , , counted]) => expect(Math.abs(counted - 0.55 * 255)).toBeLessThan(3));
    expect(drawn([0.5, 0.5], 1)[1][3]).toBe(255);
  });
});
