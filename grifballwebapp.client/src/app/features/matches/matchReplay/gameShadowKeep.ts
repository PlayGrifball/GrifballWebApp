/**
 * The sun's shadow maps kept from frame to frame. The sun and the court stand still, so a cascade's map is the same
 * picture until the view leaves what it covers; three.js draws all of them again every frame (on Sigma Stadium about
 * 3,300 draws and 39 million triangles, a third of a frame).
 *
 * The shadows are those of maps drawn every frame: three.js's cascades (CSM) already move by whole texels over the
 * court, so a texel lies on the same spot of it in every map of a cascade, kept or new. Nothing shimmers or jumps when
 * one is drawn again. Each map reaches KEPT_ROOM times as far as its slice of the view asks, in as many more texels:
 * the texels are as large as before, and the view may move that much before the map is drawn again. One that is about
 * to run out is drawn again ahead of time, one a frame; only a camera that jumps has several drawn at once.
 *
 * What moves (`movers`: the Spartans, once they cast) is drawn each frame over a copy of the still court's depth, and
 * only in the cascades it is seen in.
 */
import { reverseDepth, flatCamera } from './gameDepth';
import { isBare } from './gameFrameView';

type Three = typeof import('three');
type Object3D = InstanceType<Three['Object3D']>;
type Mesh = InstanceType<Three['Mesh']>;
type Camera = InstanceType<Three['PerspectiveCamera']>;
type Target = InstanceType<Three['WebGLRenderTarget']>;
type CSM = import('three/examples/jsm/csm/CSM.js').CSM;

/** How many times as far a map reaches as its slice of the view asks. */
export const KEPT_ROOM = 1.25;
/** How near its map's edge (in texels) the view may come: the softened shadow's reach, and the normal's offset. */
export const EDGE_TEXELS = 4;
/** From how near the edge (a share of the map) a map is drawn again ahead of time. */
export const EARLY_SHARE = 0.03;
/** The layer the sun's lights alone are on: a camera of it draws the shadow maps and nothing else. */
export const SUN_LAYER = 30;
/** The layer what moves is drawn into the maps by. */
export const MOVER_LAYER = 29;
/**
 * The layer a piece hidden to clear the view is on, and no other: the camera does not see it and the sun does. In the game
 * it stands there, so its shadow stays; and no map is drawn again for it.
 */
export const HIDDEN_LAYER = 27;
/** How far (meters) a mover's shadow may fall from it: which cascades it is drawn in. */
export const MOVER_REACH = 6;

/**
 * How much nearer the sun than a surface a caster must be to shade it, in the map's own texels: what keeps a surface from
 * shading itself is in proportion to them. One length for every cascade (1.2 m, which the farthest needs) had the near
 * ones lose the shadow of all that is within it: a Spartan's legs cast none. This is that length in the farthest's texels.
 */
export const SHADOW_BIAS_TEXELS = 1.36;
/** A map's texel on the court, in meters. */
export const texelOf = ({ camera, mapSize }: { camera: { left: number, right: number }, mapSize: { x: number } }): number => (camera.right - camera.left) / mapSize.x;

/** What this asks of the renderer: WebGL's own. */
export interface ShadowRenderer {
  render(scene: Object3D, camera: InstanceType<Three['Camera']>): void;
  setRenderTarget(target: unknown): void;
  getRenderTarget(): unknown;
  clear(): void;
  copyTextureToTexture(from: unknown, to: unknown): void;
  autoClear: boolean;
}

/** Has a cascade's map take the pieces hidden from the camera too. three.js goes by a shadow camera's own layers once it has more than the first. */
export const castHidden = (light: { shadow: { camera: { layers: { enable(layer: number): void } } } }) => light.shadow.camera.layers.enable(HIDDEN_LAYER);

/** Puts what is solid of something that moves among the movers' casters, and has all of it take the sun's shadows. */
export function castMoving(root: Object3D) {
  root.traverse(part => {
    const mesh = part as Mesh;
    if (!mesh.isMesh) return;
    mesh.receiveShadow = true;
    const materials = Array.isArray(mesh.material) ? mesh.material : [mesh.material];
    if (materials.every(m => !m.transparent && !(m as { isShaderMaterial?: boolean }).isShaderMaterial)) mesh.layers.enable(MOVER_LAYER);
  });
}

/** What of a mover casts, by itself: three.js would go through its hundred bones for each map. */
export function castersOf(mover: Object3D, casters: Object3D[] = []): Object3D[] {
  if (!mover.visible || isBare(mover)) return casters;
  if (mover.layers.isEnabled(MOVER_LAYER)) casters.push(mover);
  // (three.js looks through what a listed one holds itself)
  else for (const child of mover.children) castersOf(child, casters);
  return casters;
}

/** One shape for many movers (replayCrowd.ts): `only` has it drawn of the movers given alone. */
export interface MovingCrowd { root: Object3D, only(movers: readonly Object3D[] | null): void }

/** Whether a renderer can keep shadow maps (a test's stand-in cannot: its maps are three.js's own, drawn every frame). */
export const canKeepShadows = (renderer: unknown): renderer is ShadowRenderer => {
  const asked = renderer as Partial<ShadowRenderer> | null;
  return [asked?.render, asked?.setRenderTarget, asked?.getRenderTarget, asked?.clear, asked?.copyTextureToTexture].every(f => typeof f === 'function');
};

/** The least distance of a slice's corners from the edge of a map, as a share of the map (negative: outside it). `matrix` takes the world to the map's 0..1. */
export function roomLeft(corners: readonly InstanceType<Three['Vector3']>[], matrix: InstanceType<Three['Matrix4']>, at: InstanceType<Three['Vector3']>): number {
  let room = Infinity;
  for (const corner of corners) {
    at.copy(corner).applyMatrix4(matrix);
    room = Math.min(room, at.x, 1 - at.x, at.y, 1 - at.y);
  }
  return room;
}

/**
 * Which maps to draw again: every one the view has left (`room` under `edge`), and when there is none, the one with the
 * least room left if it is under `early`.
 */
export function mapsToDraw(rooms: readonly number[], edge: number, early: number): number[] {
  const out = rooms.flatMap((room, index) => (room < edge ? [index] : []));
  if (out.length > 0) return out;
  let least = 0;
  rooms.forEach((room, index) => { if (room < rooms[least]) least = index; });
  return rooms.length > 0 && rooms[least] < early ? [least] : [];
}

/**
 * Keeps a scene's cascades: call `draw(movers)` once a frame, after the cascades' own update and before the scene is
 * drawn. `changed` says that what casts is not what it was; pieces that are no longer `visible`, or are again, it sees by itself.
 */
export function keepShadows(THREE: Three, renderer: ShadowRenderer, csm: CSM, scene: Object3D, camera: Camera) {
  csm.shadowMapSize = Math.round(csm.shadowMapSize * KEPT_ROOM);
  const cascades = csm.lights.map((light, index) => {
    const { shadow } = light, lens = shadow.camera;
    shadow.mapSize.setScalar(csm.shadowMapSize);
    for (const side of ['left', 'right', 'top', 'bottom'] as const) lens[side] *= KEPT_ROOM;
    lens.updateProjectionMatrix();
    shadow.autoUpdate = false;
    light.layers.enable(SUN_LAYER);
    // three.js draws a map's casters by its own camera's layers when they are more than the first one
    lens.layers.enable(SUN_LAYER);
    return {
      light, shadow, index, drawn: false,
      /** The still court's depth, once something moves over it; whether it is this map's, and whether something was drawn over the map. */
      still: null as Target | null, copied: false, over: false,
    };
  });
  const sunEye = flatCamera(THREE);
  sunEye.layers.set(SUN_LAYER);
  // As three.js draws a caster that is seen from both sides, which the Spartans' armor is
  const depth = new THREE.MeshDepthMaterial({ side: THREE.DoubleSide });
  const moving = new THREE.Scene();
  moving.name = 'shadow-movers';
  moving.matrixWorldAutoUpdate = false;
  moving.overrideMaterial = depth;
  const moverEye = new THREE.OrthographicCamera();
  moverEye.matrixAutoUpdate = moverEye.matrixWorldAutoUpdate = false;
  moverEye.layers.set(MOVER_LAYER);
  // The court as the sun's drawing has it: a scene of its own, or three.js takes the scene's lights for others after each
  // (that drawing has the sun's alone) and works every lit material's shader out again
  const sunny = new THREE.Scene();
  sunny.name = 'shadow-still';
  sunny.matrixWorldAutoUpdate = false;
  const at = new THREE.Vector3();
  const corners = Array.from({ length: 8 }, () => new THREE.Vector3());

  let casters: Mesh[] | null = null;
  let shown: boolean[] = [];
  /** Whether a caster was hidden or shown again since the maps were drawn (a segment of the scoreboard). */
  const casterTurned = (): boolean => {
    if (!casters) {
      const found: Mesh[] = [];
      scene.traverse(part => { if ((part as Mesh).isMesh && part.castShadow) found.push(part as Mesh); });
      casters = found;
      shown = found.map(caster => caster.visible);
      return true;
    }
    let turned = false;
    casters.forEach((caster, index) => {
      if (caster.visible === shown[index]) return;
      shown[index] = caster.visible;
      turned = true;
    });
    return turned;
  };

  const drawStill = (which: typeof cascades) => {
    for (const cascade of which) {
      cascade.shadow.needsUpdate = true;
      cascade.drawn = true;
      cascade.copied = cascade.over = false;
    }
    const before = renderer.getRenderTarget(), clearing = renderer.autoClear;
    renderer.setRenderTarget(null);
    renderer.autoClear = false;
    sunny.children = scene.children;
    try {
      renderer.render(sunny, sunEye);
    } finally {
      sunny.children = [];
      renderer.autoClear = clearing;
      renderer.setRenderTarget(before);
    }
  };

  /** The still court's map as it was before anything moved over it. */
  const stillAgain = (cascade: (typeof cascades)[number]) => {
    const map = cascade.shadow.map?.depthTexture;
    if (!map) return;
    if (cascade.over && cascade.still) renderer.copyTextureToTexture(cascade.still.depthTexture, map);
    cascade.over = false;
  };

  const keepStill = (cascade: (typeof cascades)[number]) => {
    const map = cascade.shadow.map?.depthTexture;
    if (!map || cascade.copied) return;
    if (!cascade.still) {
      const size = csm.shadowMapSize;
      // As three.js makes a shadow map's: a copy is between depths of one format
      const texture = new THREE.DepthTexture(size, size, map.type);
      texture.format = map.format;
      cascade.still = new THREE.WebGLRenderTarget(size, size, { depthTexture: texture, format: THREE.RedFormat });
      renderer.setRenderTarget(cascade.still);
      renderer.clear();
    }
    renderer.copyTextureToTexture(map, cascade.still.depthTexture);
    cascade.copied = true;
  };

  const drawMovers = (movers: readonly Object3D[], crowd: MovingCrowd | null) => {
    const before = renderer.getRenderTarget(), clearing = renderer.autoClear;
    const far = Math.min(camera.far, csm.maxFar);
    const depths = movers.map(mover => -at.setFromMatrixPosition(mover.matrixWorld).applyMatrix4(camera.matrixWorldInverse).z);
    try {
      cascades.forEach((cascade, index) => {
        const from = (csm.breaks[index - 1] ?? 0) * far - MOVER_REACH, to = csm.breaks[index] * far + MOVER_REACH;
        const here = movers.filter((_, n) => depths[n] >= from && depths[n] <= to);
        if (here.length === 0) {
          stillAgain(cascade);
          return;
        }
        keepStill(cascade);
        stillAgain(cascade);
        const lens = cascade.shadow.camera;
        reverseDepth(moverEye, lens.reversedDepth);
        moverEye.projectionMatrix.copy(lens.projectionMatrix);
        moverEye.projectionMatrixInverse.copy(lens.projectionMatrixInverse);
        moverEye.matrixWorld.copy(lens.matrixWorld);
        moverEye.matrixWorldInverse.copy(lens.matrixWorldInverse);
        // Their own places in the scene are left as they are: only listed here
        crowd?.only(here);
        const casters = here.flatMap(mover => castersOf(mover));
        moving.children = crowd ? [...casters, crowd.root] : casters;
        renderer.setRenderTarget(cascade.shadow.map);
        renderer.autoClear = false;
        renderer.render(moving, moverEye);
        cascade.over = true;
      });
    } finally {
      crowd?.only(null);
      moving.children = [];
      renderer.autoClear = clearing;
      renderer.setRenderTarget(before);
    }
  };

  return {
    /** What casts is not what it was (a court shown, a piece added or taken away): every map is drawn again. */
    changed() { casters = null; },
    /** The maps for this frame's view, everything in its place (its world matrices as they are now). `movers` are roots in the scene, their meshes on MOVER_LAYER; `crowd` is the shape many of them have in common. `whole` is run before the still court is drawn, which is seldom: it has all of it in the scene, not the camera's part alone. */
    draw(movers: readonly Object3D[] = [], whole: () => void = () => { /* It is */ }, crowd: MovingCrowd | null = null) {
      camera.updateMatrixWorld();
      const turned = casterTurned();
      const rooms = cascades.map(({ shadow, index, drawn }) => {
        if (turned || !drawn) return -Infinity;
        const slice = csm.frustums[index].vertices;
        corners.forEach((corner, n) => corner.copy(n < 4 ? slice.near[n] : slice.far[n - 4]).applyMatrix4(camera.matrixWorld));
        return roomLeft(corners, shadow.matrix, at);
      });
      const again = mapsToDraw(rooms, EDGE_TEXELS / csm.shadowMapSize, EARLY_SHARE);
      if (again.length > 0) {
        whole();
        drawStill(again.map(index => cascades[index]));
      }
      if (movers.length > 0 || cascades.some(c => c.over)) drawMovers(movers, crowd);
      return again;
    },
    dispose() {
      for (const { still } of cascades) {
        still?.depthTexture?.dispose();
        still?.dispose();
      }
      depth.dispose();
    },
  };
}

export type KeptShadows = ReturnType<typeof keepShadows>;
