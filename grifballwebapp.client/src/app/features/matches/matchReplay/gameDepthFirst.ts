/**
 * The court's depth drawn before the court itself, so that a pixel hidden behind another is never lit: three.js draws
 * the solid pieces by material, and on Sigma Stadium about half of what it lights is covered again by a later piece.
 *
 * The picture is the same. The depth is drawn with the very vertices the pieces are lit at (`invariant`: a shader that
 * works a position out in the same steps gives the same bits), the pieces are then drawn in their usual order and
 * pass where they are as near as the depth (three.js's own test), so two pieces in one plane come out as before. A
 * piece left out of this pass only costs its light where it is hidden: the far copies (more triangles than they hide),
 * see-through and cut-out pieces, the far ring (its depth is its own: gameFar.ts), what has its own shader, what moves.
 */
type Three = typeof import('three');
type Object3D = InstanceType<Three['Object3D']>;
type Mesh = InstanceType<Three['Mesh']>;
type Material = InstanceType<Three['Material']>;
type Camera = InstanceType<Three['Camera']>;

/** A chunk every one of three.js's mesh vertex shaders has outside its main(). */
const VERTEX_TOP = 'clipping_planes_pars_vertex';
const INVARIANT = 'invariant gl_Position;\n';

/** What this asks of the renderer: WebGL's own. */
export interface DepthRenderer {
  render(scene: Object3D, camera: Camera): void;
  autoClear: boolean;
  shadowMap?: { autoUpdate?: boolean };
}

/**
 * Has every mesh shader made from now on give the same position to the bit wherever it is worked out alike. False when
 * three.js's chunk is not there: the depth may then not be drawn first.
 */
export function withSamePositions(THREE: Three): boolean {
  const chunks = THREE.ShaderChunk as Record<string, string>;
  if (typeof chunks[VERTEX_TOP] !== 'string') return false;
  if (!chunks[VERTEX_TOP].startsWith(INVARIANT)) chunks[VERTEX_TOP] = INVARIANT + chunks[VERTEX_TOP];
  return true;
}

const kindOf = (part: Object3D & { isInstancedMesh?: boolean, isBatchedMesh?: boolean }): number => (part.isBatchedMesh ? 2 : Number(!!part.isInstancedMesh));

/** Whether a piece's depth may be drawn first (see the top): every solid piece of a court is seen from both sides, and so is its depth. */
export function firstInDepth(part: Object3D, left: ReadonlySet<Object3D>, THREE: Pick<Three, 'DoubleSide'>, sets = false): boolean {
  const mesh = part as Mesh & { isInstancedMesh?: boolean, isSkinnedMesh?: boolean, isBatchedMesh?: boolean };
  if (!mesh.isMesh || ((mesh.isInstancedMesh || mesh.isBatchedMesh) && !sets) || mesh.isSkinnedMesh || left.has(mesh) || Array.isArray(mesh.material) || Object.keys(mesh.geometry.morphAttributes).length > 0) return false;
  const material = mesh.material as Material & { isMeshStandardMaterial?: boolean, displacementMap?: unknown };
  return !!material.isMeshStandardMaterial && !material.transparent && material.alphaTest === 0 && !material.alphaHash && !material.alphaToCoverage
    && material.depthWrite && material.depthTest && !material.displacementMap && !material.polygonOffset && material.side === THREE.DoubleSide;
}

/**
 * Draws a court's depth first: `draw(scene, camera, drawing)` clears the renderer's target, draws the depth of the court's
 * pieces among `scene`'s children (what the camera sees: gameFrameView.ts) into it and then runs `drawing` (the scene's own
 * drawing) without clearing. `left` are pieces to leave out.
 *
 * The pieces are drawn from a list of their own. Drawn in their scene without its lights, they would have three.js take
 * the scene's lights for others every frame, and work every lit material's shader out again (a fifth of the page's time).
 */
export function depthFirst(THREE: Three, renderer: DepthRenderer, court: Object3D, left: ReadonlySet<Object3D> = new Set()) {
  if (!withSamePositions(THREE)) return null;
  // One for pieces drawn alone, one for sets and one for batches: three.js works a shared one's shader out again at each turn
  const looks = [0, 1, 2].map(() => Object.assign(new THREE.MeshBasicMaterial({ side: THREE.DoubleSide }), { colorWrite: false }));
  const pieces = new Set<Object3D>();
  court.traverse(part => { if (firstInDepth(part, left, THREE)) pieces.add(part); });
  const list = new THREE.Scene();
  list.name = 'depth-first';
  list.matrixWorldAutoUpdate = false;
  return {
    pieces: pieces as ReadonlySet<Object3D>,
    /** Takes a set of the court's near pieces too (they hide much for their triangles, as they did one by one). */
    add(set: Object3D) { if (firstInDepth(set, left, THREE, true)) pieces.add(set); },
    /** Has a piece drawn with the rest from now on. */
    remove(piece: Object3D) { pieces.delete(piece); },
    draw(scene: Object3D, camera: Camera, drawing: () => void) {
      const clearing = renderer.autoClear, shadows = renderer.shadowMap?.autoUpdate;
      // Their own places in the scene are left as they are: only listed here
      try {
        if (renderer.shadowMap) renderer.shadowMap.autoUpdate = false;
        looks.forEach((look, kind) => {
          list.children = scene.children.filter(part => pieces.has(part) && kindOf(part) === kind);
          if (kind && list.children.length === 0) return;
          list.overrideMaterial = look;
          renderer.render(list, camera);
          renderer.autoClear = false;
        });
      } finally {
        list.children = [];
        renderer.autoClear = clearing;
        if (renderer.shadowMap) renderer.shadowMap.autoUpdate = shadows;
      }
      try {
        renderer.autoClear = false;
        drawing();
      } finally {
        renderer.autoClear = clearing;
      }
    },
    dispose() {
      for (const look of looks) look.dispose();
    },
  };
}

export type DepthFirst = NonNullable<ReturnType<typeof depthFirst>>;

/** What going on from a drawn depth asks of the renderer: WebGL's own. */
export interface SharedDepthRenderer {
  clear(color?: boolean, depth?: boolean, stencil?: boolean): void;
  copyTextureToTexture(from: unknown, to: unknown): void;
  setRenderTarget(target: unknown): void;
}

/** Whether a renderer can (a test's stand-in cannot). */
export const canShareDepth = (renderer: unknown): renderer is SharedDepthRenderer => {
  const asked = renderer as Partial<SharedDepthRenderer> | null;
  return [asked?.clear, asked?.copyTextureToTexture, asked?.setRenderTarget].every(f => typeof f === 'function');
};

/**
 * Gives `target` a depth of the same view drawn elsewhere, `from`, instead of the court's own drawn first:
 * the contact shading's, which has the solid pieces at the very positions they are lit at (`invariant`). Both must be of
 * one size and one sample a pixel. Its picture stays: the floor's reflections are still to be taken from the last frame's.
 * The target is the renderer's after.
 */
export function startWithDepth(renderer: SharedDepthRenderer, from: unknown, target: { depthTexture: unknown }): void {
  // (three.js makes a target's depth when it is first drawn into)
  renderer.setRenderTarget(target);
  renderer.copyTextureToTexture(from, target.depthTexture);
  // The copy leaves the canvas bound
  renderer.setRenderTarget(target);
}

/** Runs `drawing` into the renderer's target over the depth it was given, its old picture cleared. */
export function overDepth(renderer: SharedDepthRenderer & { autoClear: boolean }, drawing: () => void): void {
  const clearing = renderer.autoClear;
  renderer.clear(true, false, false);
  renderer.autoClear = false;
  try {
    drawing();
  } finally {
    renderer.autoClear = clearing;
  }
}
