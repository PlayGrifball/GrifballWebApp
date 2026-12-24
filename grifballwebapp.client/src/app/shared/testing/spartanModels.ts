/** Test models and set-up for the 3D scenes' tests (a profile's viewer and a team's row of Spartans). */

type Three = typeof import('three');

/** What a scene asked of the stand-in graphics fakeGraphics gives it. */
export interface FakeGraphics {
  /** The scenes' graphics factory (SceneGraphicsFactory): a renderer that draws nothing, and a blank environment. */
  readonly graphics: (THREE: Three, canvas: HTMLCanvasElement) => Promise<{
    renderer: {
      getPixelRatio(): number;
      setSize(width: number, height: number, updateStyle?: boolean): void;
      setAnimationLoop(frame: ((time: number) => void) | null): void;
      render(scene: unknown, camera: unknown): void;
      autoClear: boolean;
      clearDepth(): void;
    };
    environment: InstanceType<Three['Texture']>;
    anisotropy: number;
    gpu: { name: string | null, maxTextureSize: number };
    dispose(): void;
  }>;
  /** The size, in CSS pixels, it was last asked to draw at. */
  size: readonly [number, number] | null;
  /** The frame the scene draws over and over: null while it draws none. */
  loop: ((time: number) => void) | null;
  /** How many frames were drawn. */
  draws: number;
  /** How many times a frame's depth was cleared, to draw over it. */
  depthCleared: number;
  /** How many times the scene let go of it. */
  disposed: number;
}

/** The GPU fakeGraphics says it draws with. */
export const fakeGpu = { name: 'Test GPU', maxTextureSize: 4096 };

/** The anisotropic filtering fakeGraphics says its GPU allows. */
export const fakeAnisotropy = 8;

/**
 * Graphics for a scene that draw nothing. On CI's software WebGL (no GPU), drawing a lit model compiles its shaders on the
 * page's one thread: two seconds a test on a quiet runner, ten on a busy one, and meanwhile the page answers nothing,
 * neither Karma's ping (the browser is dropped) nor the timers of the test running then (which times out). The scenes'
 * tests check what a scene does with its models, frames and size, not its pixels: webglGraphics is tested on its own.
 */
export function fakeGraphics(pixelRatio = 1): FakeGraphics {
  const fake: FakeGraphics = {
    size: null,
    loop: null,
    draws: 0,
    depthCleared: 0,
    disposed: 0,
    graphics: async THREE => ({
      renderer: {
        getPixelRatio: () => pixelRatio,
        setSize: (width, height) => { fake.size = [width, height]; },
        setAnimationLoop: frame => { fake.loop = frame; },
        render: () => { fake.draws++; },
        autoClear: true,
        clearDepth: () => { fake.depthCleared++; },
      },
      environment: new THREE.Texture(),
      anisotropy: fakeAnisotropy,
      gpu: fakeGpu,
      dispose: () => { fake.disposed++; },
    }),
  };
  return fake;
}

/**
 * For the few tests that make real WebGL graphics (webglGraphics, the scene tokens' defaults): leaves out the room's
 * reflections and the frames, the heavy work on CI's software WebGL (see fakeGraphics).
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
/** The triangle with normals (its corners' own places). */
export const solidTriangle = (): string => `data:model/gltf+json;base64,${btoa(atob(triangle.split(',')[1]).replace('"POSITION":0', '"POSITION":0,"NORMAL":0'))}`;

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

/** The textured triangle wearing a coating (PLAYGRIFBALL_infinite_coating) whose zone 1 swatch is its picture. */
export const coatedTriangle = (size: number): string => {
  const gltf = JSON.parse(atob(texturedTriangle(size).split(',')[1]));
  const zone = {
    on: true, gradient: 0, normal: null, gradientScale: [1, 1], normalScale: [1, 1], top: [1, 1, 1], mid: [0.5, 0.5, 0.5], bot: [0, 0, 0],
    roughness: 4, roughnessBlack: 0.1, roughnessWhite: 0.4, metallic: 0, scratchColor: [1, 1, 1], scratchMetallic: 0, scratchRoughness: 1, emissive: 0,
  };
  gltf.extensionsUsed = ['PLAYGRIFBALL_infinite_coating'];
  gltf.materials[0].name = 'floor|coating:0';
  gltf.materials[0].extensions = { PLAYGRIFBALL_infinite_coating: {
    texCoord: 0, swatchTexCoord: 0, textures: {}, density: [1, 1], offset: [0, 0], grime: 0, scratch: 0, ao: 1, detailNormals: false,
    zones: [zone, null, null, null, null, null, null, null],
  } };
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

/** Whether this browser can draw WebGL 2 (no context without it); the context asked for to find out is given straight back. */
export const webgl = (() => {
  const context = document.createElement('canvas').getContext('webgl2');
  context?.getExtension('WEBGL_lose_context')?.loseContext();
  return context !== null;
})();
