import { inject, InjectionToken } from '@angular/core';
import { AppLog } from '@core/telemetry/appLog';
import { applyEnergySwords } from './energySword';
import { applyInfiniteCoatings } from './infiniteCoating';
import { createSharedTextures } from './sharedTextures';
import { boundsOf, FACING_CAMERA, onPhone, shrinkTextures, textureSize } from './spartanModel';
import { SceneGraphicsFactory, webglGraphics } from './sceneGraphics';

/** A 3D view of one model in a canvas: show a model by its address, play one of its clips, and let go of everything the view holds. */
export interface SpartanScene {
  /** Shows the model and gives the names of its clips (none when a newer model, or disposing, overtook it). */
  show(url: string): Promise<readonly string[]>;
  /** Plays the clip of that name from its start, over and over, now or once the model has loaded; a model without the clip stays as it is. */
  play(clip: string): void;
  dispose(): void;
}

export type SpartanSceneFactory = (canvas: HTMLCanvasElement) => Promise<SpartanScene>;

/** A mesh's bounds are worked out once, from the pose it is first drawn in, so a mesh its bones move is always drawn. */
export const keepInView = (THREE: typeof import('three'), group: InstanceType<typeof import('three').Group>): void => {
  group.traverse(object => {
    if (object instanceof THREE.SkinnedMesh) object.frustumCulled = false;
  });
};

/** Takes a model out of the scene and frees its geometry, materials and textures. */
export const releaseModel = (
  THREE: typeof import('three'),
  scene: InstanceType<typeof import('three').Scene>,
  group: InstanceType<typeof import('three').Group>,
): void => {
  scene.remove(group);
  group.traverse(object => {
    if (!(object instanceof THREE.Mesh)) return;
    object.geometry.dispose();
    // The places of an instanced mesh's copies are on the graphics card too
    if (object instanceof THREE.InstancedMesh) object.dispose();
    if (object instanceof THREE.SkinnedMesh) object.skeleton?.dispose();
    for (const material of Array.isArray(object.material) ? object.material : [object.material]) {
      for (const value of Object.values(material)) if (value instanceof THREE.Texture) value.dispose();
      // A shader material (the energy sword blade) holds its textures in its uniforms
      const uniforms = (material as { uniforms?: Record<string, { value: unknown }> }).uniforms ?? {};
      for (const { value } of Object.values(uniforms)) if (value instanceof THREE.Texture) value.dispose();
      material.dispose();
    }
  });
};

/** How much more than the model the view takes in: the model is this much smaller than the view. */
const FRAMING = 1.15;

/**
 * three.js is loaded here, on first use, so only a page that shows a Spartan in 3D pays for it. Drawn with WebGL unless
 * other graphics are given (a test's stand-in).
 */
export const createSpartanScene = async (
  canvas: HTMLCanvasElement,
  log: Pick<AppLog, 'warn'>,
  graphics: SceneGraphicsFactory = webglGraphics,
): Promise<SpartanScene> => {
  const [THREE, { GLTFLoader }, { OrbitControls }] = await Promise.all([
    import('three'),
    import('three/examples/jsm/loaders/GLTFLoader.js'),
    import('three/examples/jsm/controls/OrbitControls.js'),
  ]);

  const drawing = await graphics(THREE, canvas);
  const shared = createSharedTextures(drawing);
  const { renderer } = drawing;
  const scene = new THREE.Scene();
  scene.environment = drawing.environment;
  const camera = new THREE.PerspectiveCamera(30, 1, 0.1, 100);
  const controls = new OrbitControls(camera, canvas);
  controls.enableDamping = true;
  controls.enablePan = false;
  // The model stands still, facing the visitor, who turns it by dragging. One who asked for reduced motion gets the first
  // frame of each pose and a still sword blade.
  const moving = !window.matchMedia('(prefers-reduced-motion: reduce)').matches;
  const loader = new GLTFLoader();
  let model: InstanceType<typeof THREE.Group> | null = null;
  let mixer: InstanceType<typeof THREE.AnimationMixer> | null = null;
  let clips: InstanceType<typeof THREE.AnimationClip>[] = [];
  let blades: InstanceType<typeof THREE.ShaderMaterial>[] = [];
  const start = performance.now();
  let drawn = start;
  let wanted: string | null = null;
  let playing: InstanceType<typeof THREE.AnimationClip> | null = null;
  let latest = 0;
  let disposed = false;

  const pose = () => {
    const clip = mixer && clips.find(c => c.name === wanted);
    // Asked for again, the clip that is playing goes on from where it is
    if (!mixer || !clip || clip === playing) return;
    playing = clip;
    mixer.stopAllAction();
    mixer.clipAction(clip).play();
    mixer.update(0);
  };
  const resize = () => {
    const { clientWidth: width, clientHeight: height } = canvas;
    if (width === 0 || height === 0) return;
    renderer.setSize(width, height, false);
    camera.aspect = width / height;
    camera.updateProjectionMatrix();
  };
  const observer = new ResizeObserver(resize);
  observer.observe(canvas);
  resize();
  renderer.setAnimationLoop(() => {
    const now = performance.now();
    if (moving) for (const blade of blades) blade.uniforms['time'].value = (now - start) / 1000;
    // A stalled frame (a model being set up, a hidden tab) does not skip the clip ahead
    if (moving) mixer?.update(Math.min((now - drawn) / 1000, 0.1));
    drawn = now;
    controls.update();
    renderer.render(scene, camera);
  });

  return {
    async show(url) {
      const mine = ++latest;
      const gltf = await loader.loadAsync(url);
      const swords = await applyEnergySwords(THREE, gltf.scene, index => gltf.parser.getDependency('texture', index), log);
      // A desktop draws the armor's coating as the game does; a phone keeps the baked pictures
      if (!onPhone()) await applyInfiniteCoatings(THREE, gltf.scene, shared.of(gltf.parser), log, drawing.anisotropy);
      // The textures as large as the model is on screen (it fills the view's height, less a margin); on a phone, smaller
      const textures = textureSize(window.innerWidth, 1, canvas.clientHeight * renderer.getPixelRatio() / FRAMING);
      if (textures !== null && !disposed && mine === latest) await shrinkTextures(THREE, gltf.scene, textures, log);
      if (disposed || mine !== latest) {
        releaseModel(THREE, scene, gltf.scene);
        return [];
      }
      if (model) releaseModel(THREE, scene, model);
      model = gltf.scene;
      blades = swords;
      mixer = new THREE.AnimationMixer(model);
      clips = gltf.animations;
      keepInView(THREE, model);
      model.rotation.y = FACING_CAMERA;
      scene.add(model);
      pose();
      const box = boundsOf(THREE, model);
      const size = box.getSize(new THREE.Vector3());
      const center = box.getCenter(new THREE.Vector3());
      const distance = (Math.max(size.y, size.x / camera.aspect) / 2) / Math.tan(THREE.MathUtils.degToRad(camera.fov / 2)) * FRAMING;
      camera.position.set(center.x, center.y, center.z + distance + size.z / 2);
      controls.target.copy(center);
      controls.update();
      return clips.map(c => c.name);
    },
    play(clip) {
      wanted = clip;
      pose();
    },
    dispose() {
      disposed = true;
      renderer.setAnimationLoop(null);
      observer.disconnect();
      controls.dispose();
      if (model) releaseModel(THREE, scene, model);
      drawing.dispose();
    },
  };
};

export const SPARTAN_SCENE = new InjectionToken<SpartanSceneFactory>('SPARTAN_SCENE', {
  providedIn: 'root',
  factory: (): SpartanSceneFactory => {
    const log = inject(AppLog);
    return canvas => createSpartanScene(canvas, log);
  },
});
