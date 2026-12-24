import * as THREE from 'three';
import { webgl } from '@shared/testing/spartanModels';
import { flatCamera, reverseDepth } from './gameDepth';

describe('gameDepth', () => {
  it('turns a camera\'s depth round before its first frame, and leaves it where the renderer\'s is not', () => {
    const camera = new THREE.PerspectiveCamera(45, 1, 0.2, 700), straight = camera.projectionMatrix.clone();
    const depthAt = (z: number) => new THREE.Vector4(0, 0, -z, 1).applyMatrix4(camera.projectionMatrix);

    reverseDepth(camera, false);
    expect(camera.projectionMatrix).toEqual(straight);
    reverseDepth(camera, true);

    expect(camera.reversedDepth).toBeTrue();
    const near = depthAt(0.2), far = depthAt(700);
    expect(near.z / near.w).toBeCloseTo(1, 6);
    expect(far.z / far.w).toBeCloseTo(0, 6);
  });

  it('has a camera for the full-screen passes that a renderer may ask to turn round', () => {
    expect(() => (flatCamera(THREE) as unknown as { updateProjectionMatrix(): void }).updateProjectionMatrix()).not.toThrow();
  });

  it('keeps a line 1 mm over the floor in front of it from 180 m away, where the browser can', () => {
    if (!webgl) { pending('This browser has no WebGL.'); return; }
    const renderer = new THREE.WebGLRenderer({ canvas: document.createElement('canvas'), reversedDepthBuffer: true });
    if (!renderer.capabilities.reversedDepthBuffer) { renderer.dispose(); pending('This browser has no EXT_clip_control.'); return; }
    const target = new THREE.WebGLRenderTarget(16, 16, { depthTexture: new THREE.DepthTexture(16, 16, THREE.FloatType) });
    const camera = new THREE.PerspectiveCamera(10, 1, 0.2, 700);
    reverseDepth(camera, true);
    const scene = new THREE.Scene(), plane = new THREE.PlaneGeometry(200, 200);
    // The line first, the floor over it where the depths are taken for one
    const line = new THREE.Mesh(plane, new THREE.MeshBasicMaterial({ color: 0xffffff })), floor = new THREE.Mesh(plane, new THREE.MeshBasicMaterial({ color: 0 }));
    line.renderOrder = -1;
    scene.add(line, floor);
    const pixel = new Uint8Array(4), seen: number[] = [];
    for (const away of [179.3, 180, 181.7]) {
      line.position.z = -away;
      floor.position.z = -away - 0.001;
      renderer.setRenderTarget(target);
      renderer.render(scene, camera);
      renderer.readRenderTargetPixels(target, 8, 8, 1, 1, pixel);
      seen.push(pixel[0]);
    }

    expect(seen).toEqual([255, 255, 255]);
    for (const thing of [target, plane, line.material, floor.material]) thing.dispose();
    renderer.forceContextLoss();
    renderer.dispose();
  });
});
