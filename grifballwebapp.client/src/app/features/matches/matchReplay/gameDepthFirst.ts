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

/** The layer the pieces drawn first are on, beside their own. */
export const DEPTH_LAYER = 28;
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

/** Whether a piece's depth may be drawn first (see the top): every solid piece of a court is seen from both sides, and so is its depth. */
export function firstInDepth(part: Object3D, left: ReadonlySet<Object3D>, THREE: Pick<Three, 'DoubleSide'>): boolean {
  const mesh = part as Mesh & { isInstancedMesh?: boolean, isSkinnedMesh?: boolean };
  if (!mesh.isMesh || mesh.isInstancedMesh || mesh.isSkinnedMesh || left.has(mesh) || Array.isArray(mesh.material) || Object.keys(mesh.geometry.morphAttributes).length > 0) return false;
  const material = mesh.material as Material & { isMeshStandardMaterial?: boolean, displacementMap?: unknown };
  return !!material.isMeshStandardMaterial && !material.transparent && material.alphaTest === 0 && !material.alphaHash && !material.alphaToCoverage
    && material.depthWrite && material.depthTest && !material.displacementMap && !material.polygonOffset && material.side === THREE.DoubleSide;
}

/**
 * Draws a court's depth first: `draw(scene, camera, drawing)` clears the renderer's target, draws the depth into it and
 * then runs `drawing` (the scene's own drawing) without clearing. `left` are pieces to leave out.
 */
export function depthFirst(THREE: Three, renderer: DepthRenderer, court: Object3D, left: ReadonlySet<Object3D> = new Set()) {
  if (!withSamePositions(THREE)) return null;
  const both = new THREE.MeshBasicMaterial({ side: THREE.DoubleSide });
  both.colorWrite = false;
  const pieces: Mesh[] = [];
  court.traverse(part => {
    if (!firstInDepth(part, left, THREE)) return;
    part.layers.enable(DEPTH_LAYER);
    pieces.push(part as Mesh);
  });
  return {
    pieces: pieces as readonly Mesh[],
    draw(scene: Object3D, camera: Camera, drawing: () => void) {
      const holder = scene as Object3D & { overrideMaterial?: Material | null };
      const override = holder.overrideMaterial, mask = camera.layers.mask, clearing = renderer.autoClear, shadows = renderer.shadowMap?.autoUpdate;
      try {
        holder.overrideMaterial = both;
        camera.layers.set(DEPTH_LAYER);
        if (renderer.shadowMap) renderer.shadowMap.autoUpdate = false;
        renderer.render(scene, camera);
      } finally {
        holder.overrideMaterial = override;
        camera.layers.mask = mask;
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
      for (const piece of pieces) piece.layers.disable(DEPTH_LAYER);
      both.dispose();
    },
  };
}

export type DepthFirst = NonNullable<ReturnType<typeof depthFirst>>;
