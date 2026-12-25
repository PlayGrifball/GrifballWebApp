import { leaveOut } from './gameSharedUniforms';

type Three = typeof import('three');
type Material = InstanceType<Three['Material']>;
type Compile = Material['onBeforeCompile'];

/** Marks a material (its userData) whose shader is another's with a change of its own: nothing is joined to it. */
export const DRAWN_AS = 'drawnAs';

/**
 * A material's program cache key as it is now, kept for after its onBeforeCompile is replaced. three.js's default key
 * is the text of the material's onBeforeCompile at the time it is asked: a material that has no key of its own is
 * asked through a view of it that still has the onBeforeCompile of now. One with its own key (a coating's) gives that.
 */
export function programKeyOf(material: Material): () => string {
  const key = material.customProgramCacheKey;
  const asNow = Object.create(material, { onBeforeCompile: { value: material.onBeforeCompile } }) as Material;
  return () => key.call(asNow);
}

/**
 * Joins `patch` to a material's shader, after what its own onBeforeCompile does, and `name` to its program cache key.
 *
 * The key is what keeps two materials from drawing with one program. three.js shares a compiled program between all
 * materials with the same key, and its default key is the text of the material's onBeforeCompile alone: the outermost
 * patch's, the same text whatever it wraps. Two materials patched alike last but differently before (a court's piece
 * with the fog, a Spartan's without it yet) then share whichever's shader was compiled first, while each uploads only
 * the uniforms its own patches named. A sampler the shader has and the material does not name is never given a
 * texture unit by that material: it keeps the unit the other's last upload gave it, which this one's upload hands to
 * another sampler, and a sampler2D and a samplerCube on one unit is an invalid draw (WebGL drops it). With every
 * patch's name in the key, a program is shared only by materials patched the same way in the same order.
 */
export function joinShader(material: Material, name: string, patch: Compile): void {
  // One that is drawn as another is takes what joins that one
  if (material.userData[DRAWN_AS]) return;
  if (!Object.hasOwn(material, 'onBeforeCompile')) joinedAlone.add(material);
  const own = material.onBeforeCompile, key = programKeyOf(material);
  material.onBeforeCompile = (shader, renderer) => {
    own.call(material, shader, renderer);
    patch.call(material, shader, renderer);
    leaveOut(shader.uniforms);
  };
  material.customProgramCacheKey = () => `${key()}|${name}`;
  material.needsUpdate = true;
}

/** Materials whose shader is three.js's own with what was joined to it (joinShader), and nothing else. */
const joinedAlone = new WeakSet<Material>();
/** Whether a copy of a material looks as it does once it is given what was joined to its shader (copyJoined). */
export const canCopy = (material: Material): boolean => !Object.hasOwn(material, 'onBeforeCompile') || joinedAlone.has(material);
/** Gives `to`, a copy of `from` (one that canCopy), what was joined to that one's shader so far: clone() leaves it out. */
export function copyJoined(from: Material, to: Material): void {
  if (!joinedAlone.has(from)) return;
  to.onBeforeCompile = from.onBeforeCompile;
  to.customProgramCacheKey = programKeyOf(from);
  joinedAlone.add(to);
}
