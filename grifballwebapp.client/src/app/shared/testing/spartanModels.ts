/** Test models and set-up for the 3D scenes' tests (a profile's viewer and a team's row of Spartans). */

/**
 * Leaves out the scene's heavy graphics work, the room's reflections and the frames: software WebGL (CI has no GPU) is
 * still at it seconds after a test ends, and the browser freezes meanwhile, in whatever test runs then. That fails that
 * test on its timeout, or the run when Karma drops the browser. These tests check what the scene does, not its pixels.
 */
export async function skipHeavyGraphics(): Promise<void> {
  const THREE = await import('three');
  spyOn(THREE.PMREMGenerator.prototype, 'fromScene').and.callFake(() => new THREE.WebGLCubeRenderTarget(1));
  spyOn(window, 'requestAnimationFrame').and.returnValue(0);
}

// A one-triangle glTF, as a data address
export const triangleWith = (clip: string | null): string => {
  const bytes = new Uint8Array(new Float32Array([0, 0, 0, 1, 0, 0, 0, 1, 0, 0, 5, 0, 0]).buffer);
  const animated = clip !== null;
  const gltf = {
    asset: { version: '2.0' }, scene: 0, scenes: [{ nodes: [0] }], nodes: [{ mesh: 0 }],
    meshes: [{ primitives: [{ attributes: { POSITION: 0 } }] }],
    accessors: [{ bufferView: 0, componentType: 5126, count: 3, type: 'VEC3', min: [0, 0, 0], max: [1, 1, 0] }, ...(animated ? [{ bufferView: 0, byteOffset: 36, componentType: 5126, count: 1, type: 'SCALAR', min: [0], max: [0] }, { bufferView: 0, byteOffset: 40, componentType: 5126, count: 1, type: 'VEC3' }] : [])],
    ...(animated ? { animations: [{ name: clip, samplers: [{ input: 1, output: 2 }], channels: [{ sampler: 0, target: { node: 0, path: 'translation' } }] }] } : {}),
    bufferViews: [{ buffer: 0, byteLength: 52 }],
    buffers: [{ byteLength: 52, uri: `data:application/octet-stream;base64,${btoa(String.fromCodePoint(...bytes))}` }],
  };
  return `data:model/gltf+json;base64,${btoa(JSON.stringify(gltf))}`;
};
export const triangle = triangleWith(null);

/** The triangle with a size × size picture on it. */
export const texturedTriangle = (size: number): string => {
  const gltf = JSON.parse(atob(triangle.split(',')[1]));
  const picture = document.createElement('canvas');
  picture.width = picture.height = size;
  gltf.images = [{ uri: picture.toDataURL('image/png') }];
  gltf.textures = [{ source: 0 }];
  gltf.materials = [{ pbrMetallicRoughness: { baseColorTexture: { index: 0 } } }];
  gltf.meshes[0].primitives[0].material = 0;
  return `data:model/gltf+json;base64,${btoa(JSON.stringify(gltf))}`;
};

// The triangle with a clip that moves it from 2 to 3 over a second
export const movingTriangle = (): string => {
  const bytes = new Uint8Array(new Float32Array([0, 0, 0, 1, 0, 0, 0, 1, 0, 0, 1, 2, 0, 0, 3, 0, 0]).buffer);
  const gltf = {
    asset: { version: '2.0' }, scene: 0, scenes: [{ nodes: [0] }], nodes: [{ mesh: 0 }],
    meshes: [{ primitives: [{ attributes: { POSITION: 0 } }] }],
    accessors: [
      { bufferView: 0, componentType: 5126, count: 3, type: 'VEC3', min: [0, 0, 0], max: [1, 1, 0] },
      { bufferView: 0, byteOffset: 36, componentType: 5126, count: 2, type: 'SCALAR', min: [0], max: [1] },
      { bufferView: 0, byteOffset: 44, componentType: 5126, count: 2, type: 'VEC3' },
    ],
    animations: [{ name: 'stance', samplers: [{ input: 1, output: 2 }], channels: [{ sampler: 0, target: { node: 0, path: 'translation' } }] }],
    bufferViews: [{ buffer: 0, byteLength: 68 }],
    buffers: [{ byteLength: 68, uri: `data:application/octet-stream;base64,${btoa(String.fromCodePoint(...bytes))}` }],
  };
  return `data:model/gltf+json;base64,${btoa(JSON.stringify(gltf))}`;
};

export const webgl = (() => { try { return !!document.createElement('canvas').getContext('webgl2'); } catch { return false; } })();
