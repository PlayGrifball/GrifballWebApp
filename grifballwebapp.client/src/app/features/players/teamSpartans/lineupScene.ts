import { inject, InjectionToken } from '@angular/core';
import { AppLog } from '@core/telemetry/appLog';
import { applyEnergySwords } from '../profile/spartanViewer/energySword';
import { keepInView, releaseModel } from '../profile/spartanViewer/spartanScene';

/** Metres between two Spartans' middles: room for a floss or a dab without hitting the next one. */
export const LINEUP_SPACING = 1.15;
/** The fewest places the camera frames, so one or two Spartans are not shown huge. */
export const LINEUP_MIN_PLACES = 3;
/** Metres of height the view shows, from just under the feet to above the helmets. */
export const LINEUP_HEIGHT = 2.5;

/** The width the camera frames, in metres; the canvas is this wide to LINEUP_HEIGHT tall, so each place is a column. */
export const lineupWidth = (places: number): number => Math.max(places, LINEUP_MIN_PLACES) * LINEUP_SPACING;

/** The moves the row shows from behind: the Spartan turns its back to the camera. */
export const FROM_BEHIND: ReadonlySet<string> = new Set(['Twerk']);

/** About how tall a Spartan stands, in metres: the share of the view's height one takes up. */
const SPARTAN_HEIGHT = 2.1;

/**
 * The largest side a texture is kept at for a Spartan this many device pixels tall: half its height on screen, as a
 * power of two from 128 to 512 (the renders' own size). A texture covers one piece of armour, a small part of the
 * Spartan, so this is still more detail than the screen shows; full size, a phone runs out of memory after two Spartans.
 */
export const textureSize = (spartanPixels: number): number => {
  let size = 128;
  while (size < 512 && size * 2 <= spartanPixels / 2) size *= 2;
  return size;
};

/** Every texture the model's materials draw with, the energy sword blade's (in its uniforms) included. */
const texturesOf = (THREE: typeof import('three'), root: InstanceType<typeof import('three').Object3D>): Set<InstanceType<typeof import('three').Texture>> => {
  const found = new Set<InstanceType<typeof import('three').Texture>>();
  root.traverse(object => {
    if (!(object instanceof THREE.Mesh)) return;
    for (const material of Array.isArray(object.material) ? object.material : [object.material]) {
      const uniforms = (material as { uniforms?: Record<string, { value: unknown }> }).uniforms ?? {};
      for (const value of [...Object.values(material), ...Object.values(uniforms).map(u => u.value)])
        if (value instanceof THREE.Texture) found.add(value);
    }
  });
  return found;
};

/**
 * Scales each of the model's textures larger than `size` down to it, before it is ever drawn, and lets go of the full
 * size picture. Their data is kept as it is (no premultiplied alpha, no colour conversion): many are masks and normals.
 */
export const shrinkTextures = async (THREE: typeof import('three'), root: InstanceType<typeof import('three').Object3D>, size: number): Promise<void> => {
  await Promise.all([...texturesOf(THREE, root)].map(async texture => {
    const image = texture.image as (ImageBitmapSource & { width: number; height: number; close?: () => void }) | null;
    if (!image || (image.width <= size && image.height <= size)) return;
    const scale = size / Math.max(image.width, image.height);
    texture.image = await createImageBitmap(image, {
      resizeWidth: Math.max(1, Math.round(image.width * scale)),
      resizeHeight: Math.max(1, Math.round(image.height * scale)),
      resizeQuality: 'high',
      premultiplyAlpha: 'none',
      colorSpaceConversion: 'none',
    });
    image.close?.();
    texture.needsUpdate = true;
  }));
};

/** A row of Spartans standing side by side in one canvas, each playing its own clip; the camera stays still. */
export interface LineupScene {
  /**
   * Stands the model in its place (0 is the left end) playing the first of the clips it has, or as it comes when it has
   * none of them. Gives the clip played (null for none, or when disposing overtook the load).
   */
  place(index: number, url: string, clips: readonly string[]): Promise<string | null>;
  dispose(): void;
}

/** Makes the scene; `lost` is called if the browser takes the canvas's WebGL away (out of GPU memory, say). */
export type LineupSceneFactory = (canvas: HTMLCanvasElement, places: number, lost: () => void) => Promise<LineupScene>;

/** three.js is loaded here, on first use, so only a page that shows Spartans in 3D pays for it. */
export const createLineupScene = async (canvas: HTMLCanvasElement, places: number, lost: () => void, log: Pick<AppLog, 'warn'>): Promise<LineupScene> => {
  const [THREE, { GLTFLoader }, { RoomEnvironment }] = await Promise.all([
    import('three'),
    import('three/examples/jsm/loaders/GLTFLoader.js'),
    import('three/examples/jsm/environments/RoomEnvironment.js'),
  ]);

  const renderer = new THREE.WebGLRenderer({ canvas, antialias: true, alpha: true });
  renderer.setPixelRatio(Math.min(window.devicePixelRatio, 2));
  // The same view transform as the profile's viewer and the renders (Khronos PBR Neutral)
  renderer.toneMapping = THREE.NeutralToneMapping;
  const scene = new THREE.Scene();
  const environment = new THREE.PMREMGenerator(renderer);
  const room = new RoomEnvironment();
  const environmentMap = environment.fromScene(room, 0.04);
  room.dispose();
  scene.environment = environmentMap.texture;

  // Straight on, level with the middle of the view: the plane the feet stand on spans exactly the frame's width
  const width = lineupWidth(places);
  const camera = new THREE.PerspectiveCamera(30, width / LINEUP_HEIGHT, 0.1, 100);
  const distance = (LINEUP_HEIGHT / 2) / Math.tan(THREE.MathUtils.degToRad(camera.fov / 2));
  camera.position.set(0, LINEUP_HEIGHT / 2 - 0.1, distance);
  camera.lookAt(0, LINEUP_HEIGHT / 2 - 0.1, 0);

  // A visitor who asked for reduced motion sees everyone still, in their stance
  const moving = !window.matchMedia('(prefers-reduced-motion: reduce)').matches;
  const loader = new GLTFLoader();
  const models: InstanceType<typeof THREE.Group>[] = [];
  const mixers: InstanceType<typeof THREE.AnimationMixer>[] = [];
  const blades: InstanceType<typeof THREE.ShaderMaterial>[] = [];
  const start = performance.now();
  let drawn = start;
  let disposed = false;
  let seen = false;
  /** Draws the row once: all a still row (reduced motion) needs, after a change. */
  const still = () => {
    if (!moving && seen && !disposed) renderer.render(scene, camera);
  };

  const resize = () => {
    const { clientWidth, clientHeight } = canvas;
    if (clientWidth === 0 || clientHeight === 0) return;
    renderer.setSize(clientWidth, clientHeight, false);
    camera.aspect = clientWidth / clientHeight;
    camera.updateProjectionMatrix();
    still();
  };
  const frame = () => {
    const now = performance.now();
    if (moving) for (const blade of blades) blade.uniforms['time'].value = (now - start) / 1000;
    // A stalled frame (a model being set up, a hidden tab) does not skip the clips ahead
    if (moving) for (const mixer of mixers) mixer.update(Math.min((now - drawn) / 1000, 0.1));
    drawn = now;
    renderer.render(scene, camera);
  };
  const resizer = new ResizeObserver(resize);
  resizer.observe(canvas);
  resize();
  // Off screen, the row is not drawn: a team of skinned Spartans is too much to animate for nobody. A still row is
  // drawn only when something changes, never frame after frame.
  const watcher = new IntersectionObserver(entries => {
    if (disposed) return;
    seen = entries.some(e => e.isIntersecting);
    if (seen) drawn = performance.now();
    renderer.setAnimationLoop(seen && moving ? frame : null);
    still();
  });
  watcher.observe(canvas);
  // The browser can take the context away (a phone out of GPU memory): stop, and say so rather than show an empty box
  const onLost = (event: Event) => {
    event.preventDefault();
    renderer.setAnimationLoop(null);
    disposed = true;
    lost();
  };
  canvas.addEventListener('webglcontextlost', onLost);

  return {
    async place(index, url, clips) {
      const gltf = await loader.loadAsync(url);
      const swords = await applyEnergySwords(THREE, gltf.scene, i => gltf.parser.getDependency('texture', i), log);
      const model = gltf.scene;
      if (!disposed) await shrinkTextures(THREE, model, textureSize(canvas.clientHeight * renderer.getPixelRatio() * SPARTAN_HEIGHT / LINEUP_HEIGHT));
      if (disposed) {
        releaseModel(THREE, scene, model);
        return null;
      }
      keepInView(THREE, model);
      const wanted = moving ? clips : ['stance', 'neutral'];
      const clip = wanted.map(name => gltf.animations.find(c => c.name === name)).find(c => c !== undefined) ?? null;
      // A model's front is its +x: turned a quarter to face the camera (+z), or the other way, back on, for a move
      // seen from behind
      model.rotation.y = clip && FROM_BEHIND.has(clip.name) ? Math.PI / 2 : -Math.PI / 2;
      // Feet on the floor, in the middle of its place, measured standing as it was modelled (before a clip moves it)
      const box = new THREE.Box3().setFromObject(model);
      const center = box.getCenter(new THREE.Vector3());
      const x = (index - (places - 1) / 2) * LINEUP_SPACING;
      model.position.set(x - center.x, -box.min.y, -center.z);
      const mixer = new THREE.AnimationMixer(model);
      if (clip) {
        // Each starts at its own point of its clip, so two of the same move are not in step
        mixer.clipAction(clip).play();
        mixer.update(moving ? index * 0.37 % Math.max(clip.duration, 0.01) : 0);
      }
      scene.add(model);
      models.push(model);
      mixers.push(mixer);
      blades.push(...swords);
      still();
      return clip?.name ?? null;
    },
    dispose() {
      disposed = true;
      canvas.removeEventListener('webglcontextlost', onLost);
      renderer.setAnimationLoop(null);
      resizer.disconnect();
      watcher.disconnect();
      for (const model of models) releaseModel(THREE, scene, model);
      environmentMap.dispose();
      environment.dispose();
      // The context goes back now, not whenever it is collected: a page that rebuilds the row never piles them up
      renderer.forceContextLoss();
      renderer.dispose();
    },
  };
};

export const LINEUP_SCENE = new InjectionToken<LineupSceneFactory>('LINEUP_SCENE', {
  providedIn: 'root',
  factory: (): LineupSceneFactory => {
    const log = inject(AppLog);
    return (canvas, places, lost) => createLineupScene(canvas, places, lost, log);
  },
});
