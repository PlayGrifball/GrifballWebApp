import { inject, InjectionToken } from '@angular/core';
import { AppLog } from '@core/telemetry/appLog';
import { applyEnergySwords } from '../profile/spartanViewer/energySword';
import { keepInView, releaseModel } from '../profile/spartanViewer/spartanScene';
import { applyInfiniteCoatings } from '../profile/spartanViewer/infiniteCoating';
import { createSharedTextures } from '../profile/spartanViewer/sharedTextures';
import { boundsOf, FACING_CAMERA, onPhone, shrinkTextures, textureSize } from '../profile/spartanViewer/spartanModel';
import { SceneGraphicsFactory, webglGraphics } from '../profile/spartanViewer/sceneGraphics';

/** Meters between two Spartans' middles: room for a floss or a dab without hitting the next one. */
export const LINEUP_SPACING = 1.15;
/** The fewest places the camera frames, so one or two Spartans are not shown huge. */
export const LINEUP_MIN_PLACES = 3;
/** Meters of height the view shows, from just under the feet to above a waving hand. */
export const LINEUP_HEIGHT = 2.7;

/** The width the camera frames, in meters; the canvas is this wide to LINEUP_HEIGHT tall, so each place is a column. */
export const lineupWidth = (places: number): number => Math.max(places, LINEUP_MIN_PLACES) * LINEUP_SPACING;

/** The moves the row shows from behind: the Spartan turns its back to the camera. */
export const FROM_BEHIND: ReadonlySet<string> = new Set(['Twerk']);

/** About how tall a Spartan stands, in meters: the share of the view's height one takes up. */
const SPARTAN_HEIGHT = 2.1;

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

/**
 * three.js is loaded here, on first use, so only a page that shows Spartans in 3D pays for it. Drawn with WebGL (lit and
 * toned as the profile's viewer is) unless other graphics are given (a test's stand-in).
 */
export const createLineupScene = async (
  canvas: HTMLCanvasElement,
  places: number,
  lost: () => void,
  log: Pick<AppLog, 'warn'>,
  graphics: SceneGraphicsFactory = webglGraphics,
): Promise<LineupScene> => {
  const [THREE, { GLTFLoader }] = await Promise.all([
    import('three'),
    import('three/examples/jsm/loaders/GLTFLoader.js'),
  ]);

  const drawing = await graphics(THREE, canvas);
  const shared = createSharedTextures(drawing);
  const { renderer } = drawing;
  const scene = new THREE.Scene();
  scene.environment = drawing.environment;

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
      if (!onPhone()) await applyInfiniteCoatings(THREE, gltf.scene, shared.of(gltf.parser), log, drawing.anisotropy);
      const model = gltf.scene;
      const size = textureSize(window.innerWidth, places, canvas.clientHeight * renderer.getPixelRatio() * SPARTAN_HEIGHT / LINEUP_HEIGHT);
      if (!disposed && size !== null) await shrinkTextures(THREE, model, size, log);
      if (disposed) {
        releaseModel(THREE, scene, model);
        return null;
      }
      keepInView(THREE, model);
      const wanted = moving ? clips : ['stance', 'neutral'];
      const clip = wanted.map(name => gltf.animations.find(c => c.name === name)).find(c => c !== undefined) ?? null;
      // A model's front is its +x: turned a quarter to face the camera (+z), or the other way, back on, for a move
      // seen from behind
      model.rotation.y = clip && FROM_BEHIND.has(clip.name) ? FACING_CAMERA + Math.PI : FACING_CAMERA;
      // Feet on the floor, in the middle of its place, measured standing as it was modeled (before a clip moves it)
      const box = boundsOf(THREE, model);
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
      // The WebGL context goes back now (its loss no longer listened for, so not reported)
      drawing.dispose();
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
