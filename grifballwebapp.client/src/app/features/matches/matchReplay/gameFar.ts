/**
 * What a map builds far beyond the camera's far plane, kept in the picture. Sigma Stadium's "Halo ring" is such a thing:
 * not part of the game's sky but ten Forge objects of the map itself ("Forerunner Totem Ring C", scaled to rings 34 km
 * across that rise along the court's long axis), which the court's file already holds. A camera whose far plane is a
 * few kilometers away clips every part of them one can see.
 *
 * Their meshes are drawn with their depth set just inside the far plane instead: z = w - bias in clip space, which is
 * 1 - bias / w after the divide. That keeps them in the right order among themselves (farther is deeper), behind
 * everything nearer than the far plane but its last stretch, and never clipped by it. Their fog is worked out by pixel
 * where they already have it (fogByPixel): the ring's faces are too long for the corners' fog. The rest of their material is
 * untouched, so they are lit like the court.
 */
import { fogByPixel } from './gameFog';
import { programKeyOf } from './shaderPatch';

type Three = typeof import('three');
type Object3D = InstanceType<Three['Object3D']>;
type Mesh = InstanceType<Three['Mesh']>;
type Material = InstanceType<Three['Material']>;

interface Shader { uniforms: Record<string, { value: unknown }>, vertexShader: string, fragmentShader: string }

const kept = new WeakSet<Object3D>();
/** Whether a mesh is kept in the picture past the far plane: a pass that draws it with another material (gameAo.ts) has it cut off there. */
export const isFarPiece = (part: Object3D): boolean => kept.has(part);

/** The line that sets the depth, put last in the vertex shader's main. */
export const FAR_DEPTH = `
#ifdef USE_REVERSED_DEPTH_BUFFER
gl_Position.z = 0.5 * farBias;
#else
gl_Position.z = gl_Position.w - farBias;
#endif
`;

/**
 * The far meshes under `root`: those bigger than the view itself (their bounding sphere's radius is over `beyond`,
 * scene units: the ring) and those wholly farther than `beyond` from the scene's origin. Not a piece of the map that
 * only reaches past it (a cliff beside the court, the far plane through it): that stays as it is, in its place among
 * the near pieces and casting its shadow on them; what of it lies past the far plane is cut off. Nor one
 * drawn by a shader of its own (an effect's): that places its points itself, and moves by uniforms a copy would not share.
 */
export function farMeshes(THREE: Three, root: Object3D, beyond: number): Mesh[] {
  root.updateWorldMatrix(true, true);
  const found: Mesh[] = [];
  const sphere = new THREE.Sphere();
  root.traverse(node => {
    const mesh = node as Mesh;
    if (!mesh.isMesh || !mesh.geometry) return;
    if ((Array.isArray(mesh.material) ? mesh.material : [mesh.material]).some(material => (material as { isShaderMaterial?: boolean }).isShaderMaterial)) return;
    if (!mesh.geometry.boundingSphere) mesh.geometry.computeBoundingSphere();
    if (!mesh.geometry.boundingSphere) return;
    sphere.copy(mesh.geometry.boundingSphere).applyMatrix4(mesh.matrixWorld);
    if (sphere.radius > beyond || sphere.center.length() - sphere.radius > beyond) found.push(mesh);
  });
  return found;
}

/** A vertex shader with the far depth as the last line of its main (once). */
export function withFarDepth(vertexShader: string): string {
  if (vertexShader.includes(FAR_DEPTH)) return vertexShader;
  const end = vertexShader.lastIndexOf('}');
  return end < 0 ? vertexShader : `uniform float farBias;\n${vertexShader.slice(0, end)}  ${FAR_DEPTH}\n${vertexShader.slice(end)}`;
}

const SHADOW_READERS = '#include <shadowmap_pars_fragment>';
/**
 * A fragment shader that finds no shadow without looking at a map. A far piece takes none (keepFarMeshes), but its shader
 * would still have the sun's four maps among the 16 pictures Windows and Macs allow: the ring had all 16. The compiler
 * leaves out a picture that nothing reads.
 */
export const withoutShadowMaps = (fragmentShader: string): string =>
  fragmentShader.replace(SHADOW_READERS, `${SHADOW_READERS}\n#define getShadow( map, size, intensity, bias, radius, coord ) 1.0`);

/**
 * Keeps the far meshes under `root` (farMeshes: beyond `beyond` scene units of the origin, the camera's far plane or a
 * little less) from being clipped by the far plane. Each gets its own copy of its material, since a near mesh may share
 * it, whose vertex shader ends with the far depth; what the material's own onBeforeCompile does at that moment (the
 * court's coating, and the fog and the shadow cascades if they are already on it) still runs first, and the copy has
 * the first's defines (the cascades': without them it would be lit by every cascade's light at once). Called before
 * the fog and the cascades, they find the copies like any other material; called after, add `materials` (the copies)
 * to what the fog keeps as done, or its next look over the scene patches them a second time, which does not compile.
 * They cast and take no shadows (say so again after anything that turns shadows on for every mesh) and are never culled. `bias` is the depth's bias, the
 * camera's near plane by default (0.2): change `uniforms.farBias.value` when the camera's changes.
 * Not for a renderer with a logarithmic depth buffer, which writes its own depth.
 */
export function keepFarMeshes(THREE: Three, root: Object3D, beyond: number, bias = 0.2) {
  const uniforms = { farBias: { value: bias } };
  const copies = new Map<Material, Material>();
  const copy = (material: Material) => {
    const known = copies.get(material);
    if (known) return known;
    // A coated piece (the mountains) keeps the fog by its corners, some ten meters apart: its shader has no room for the
    // fog's two tables among the 16 pictures Windows and Macs allow
    const coated = material.name.includes('|coating:');
    const made = material.clone();
    // clone() starts from the material type's own defines: what was put on this one since (USE_CSM) would be lost
    const defines = (material as { defines?: Record<string, unknown> }).defines;
    if (defines) (made as { defines?: Record<string, unknown> }).defines = { ...defines };
    // The first's key as it is now (programKeyOf): what joins the first later is not in the copy's shader
    const compile = material.onBeforeCompile, key = programKeyOf(material);
    made.onBeforeCompile = (shader, renderer) => {
      compile.call(made, shader, renderer);
      const patched = shader as unknown as Shader;
      if (!coated) fogByPixel(patched);
      patched.uniforms['farBias'] = uniforms.farBias;
      patched.vertexShader = withFarDepth(patched.vertexShader);
      patched.fragmentShader = withoutShadowMaps(patched.fragmentShader);
    };
    made.customProgramCacheKey = () => `${key()}|far-depth`;
    // What its shader reads, for whoever asks what pictures a coating has (gameSharedLooks.ts)
    const { uniforms: read } = material as { uniforms?: unknown };
    if (read) Object.assign(made, { uniforms: read });
    copies.set(material, made);
    return made;
  };
  const meshes = farMeshes(THREE, root, beyond);
  for (const mesh of meshes) {
    mesh.material = Array.isArray(mesh.material) ? mesh.material.map(copy) : copy(mesh.material);
    mesh.frustumCulled = false;
    kept.add(mesh);
    mesh.castShadow = mesh.receiveShadow = false;
  }
  return { meshes, materials: [...copies.values()], uniforms, dispose: () => { for (const made of copies.values()) made.dispose(); } };
}
