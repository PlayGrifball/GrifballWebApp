import type { Camera, Object3D, Texture } from 'three';

type Three = typeof import('three');

/** What a 3D scene asks of the renderer that draws it in its canvas. */
export interface SceneRenderer {
  getPixelRatio(): number;
  setSize(width: number, height: number, updateStyle?: boolean): void;
  /** Draws frame after frame with this (null stops). */
  setAnimationLoop(frame: ((time: number) => void) | null): void;
  render(scene: Object3D, camera: Camera): void;
  /** Whether a render clears what was drawn first; a scene drawn over another turns it off for that render. */
  autoClear: boolean;
  /** Clears the depth alone: what is drawn next is drawn over what was drawn, whatever its distance. */
  clearDepth(): void;
  /** Puts a texture on the graphics card now, not when it is first drawn. */
  initTexture?(texture: Texture): void;
}

/** A canvas's renderer and the light its models reflect, and the way to let go of both. */
export interface SceneGraphics {
  readonly renderer: SceneRenderer;
  readonly environment: Texture;
  /**
   * The light a scene (a sky) gives from all round, as the environment's is made (prefiltered for reflections); freed
   * with dispose. Drawn from the scene's origin, or from `view`'s place with what stands between its near and far
   * (a court's surroundings from inside it). None where the graphics cannot make one: the room's environment stays.
   */
  environmentOf?(scene: Object3D, view?: EnvironmentView): { readonly texture: Texture, dispose(): void };
  /** How many samples a texture seen at a slant may take (anisotropic filtering): the most the GPU allows; 1 is none. */
  readonly anisotropy: number;
  /** The GPU, for the logs: its name as the browser gives it (null when it gives none), and its largest texture side. */
  readonly gpu: { readonly name: string | null, readonly maxTextureSize: number };
  dispose(): void;
}

/** Where a scene's surroundings are drawn from for its reflections (world axes), and how near and far they reach. */
export interface EnvironmentView {
  readonly position: readonly [number, number, number];
  readonly near: number;
  readonly far: number;
  /** For `drawnBy`: what is drawn before each of its faces, with the face's camera and its pixels a side. */
  readonly beforeFace?: (camera: InstanceType<Three['PerspectiveCamera']>, side: number) => void;
  /** Draws and blurs them its own way (a game's), instead of three.js's prefiltered levels. */
  readonly drawnBy?: (THREE: Three, renderer: InstanceType<Three['WebGLRenderer']>, scene: Object3D, view: EnvironmentView) => { readonly texture: Texture, dispose(): void };
}

/** Makes a canvas's graphics: WebGL in the app (webglGraphics); the scenes' tests give a stand-in that draws nothing. */
export type SceneGraphicsFactory = (THREE: Three, canvas: HTMLCanvasElement) => Promise<SceneGraphics>;

/**
 * The GPU's name as the browser gives it: the real one where it allows (WEBGL_debug_renderer_info, Chrome's "ANGLE (...)"),
 * else its generic one (Firefox and Safari may say only "WebKit WebGL"). Null when it says nothing.
 */
export const gpuName = (gl: Pick<WebGLRenderingContext, 'getExtension' | 'getParameter' | 'RENDERER'>): string | null => {
  const info = gl.getExtension('WEBGL_debug_renderer_info');
  const name: unknown = info ? gl.getParameter(info.UNMASKED_RENDERER_WEBGL) : gl.getParameter(gl.RENDERER);
  return typeof name === 'string' && name.length > 0 ? name : null;
};

/**
 * three.js's WebGL renderer, lit by a room's reflections, in the renders' view transform. `reversedDepth`: far is 0, for
 * a scene hundreds of meters deep, where the browser can (EXT_clip_control; three.js says so and goes on without).
 */
export const webglGraphics = async (THREE: Three, canvas: HTMLCanvasElement, reversedDepth = false): Promise<SceneGraphics> => {
  const { RoomEnvironment } = await import('three/examples/jsm/environments/RoomEnvironment.js');
  const renderer = new THREE.WebGLRenderer({ canvas, antialias: true, alpha: true, reversedDepthBuffer: reversedDepth });
  renderer.setPixelRatio(Math.min(window.devicePixelRatio, 2));
  // The renders' view transform (Khronos PBR Neutral): saturated colors, the blade's blue among them, stay saturated
  renderer.toneMapping = THREE.NeutralToneMapping;
  const generator = new THREE.PMREMGenerator(renderer);
  const room = new RoomEnvironment();
  const environment = generator.fromScene(room, 0.04);
  room.dispose();
  return {
    renderer,
    environment: environment.texture,
    anisotropy: renderer.capabilities.getMaxAnisotropy(),
    gpu: { name: gpuName(renderer.getContext()), maxTextureSize: renderer.capabilities.maxTextureSize },
    environmentOf(scene, view) {
      if (view?.drawnBy) return view.drawnBy(THREE, renderer, scene, view);
      const made = view
        ? generator.fromScene(scene as InstanceType<Three['Scene']>, 0, view.near, view.far, { position: new THREE.Vector3(...view.position) })
        : generator.fromScene(scene as InstanceType<Three['Scene']>, 0, 0.1, 1000);
      return { texture: made.texture, dispose: () => made.dispose() };
    },
    dispose() {
      environment.dispose();
      generator.dispose();
      // The context goes back now, not whenever it is collected: a page that makes scene after scene never piles them up
      renderer.forceContextLoss();
      renderer.dispose();
    },
  };
};
