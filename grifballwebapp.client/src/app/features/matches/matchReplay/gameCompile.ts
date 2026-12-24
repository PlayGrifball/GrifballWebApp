/**
 * A model's shaders made, and its pictures sent to the graphics card, before it is first drawn. three.js does both when
 * a material is first seen and waits there and then: a whole court's are some 60 shaders and 160 pictures, and the page
 * stood still for 15 seconds or more. Handed over together, the browser makes the shaders side by side in the background;
 * what the page itself must do is done a little at a time, so it goes on answering.
 */
type Three = typeof import('three');
type Object3D = InstanceType<Three['Object3D']>;
type Texture = InstanceType<Three['Texture']>;
type Camera = InstanceType<Three['Camera']>;

/** What this asks of the renderer: WebGL's own. */
export interface CompileRenderer {
  compileAsync(root: Object3D, camera: Camera, scene: Object3D): Promise<unknown>;
  compile(root: Object3D, camera: Camera, scene: Object3D): unknown;
  initTexture(texture: Texture): void;
  getRenderTarget(): unknown;
  setRenderTarget(target: unknown): void;
  info: { programs: { getUniforms(): unknown }[] | null };
  /** What three.js keeps of a material: once its shader is made, all the shader reads. */
  properties: { get(material: unknown): unknown };
  getContext(): Fences;
}
/** What tells when the graphics card has done all it was given, and what the browser can do: WebGL 2's own. */
export type Fences = Pick<WebGL2RenderingContext, 'getSupportedExtensions' | 'fenceSync' | 'flush' | 'getSyncParameter' | 'deleteSync' | 'SYNC_GPU_COMMANDS_COMPLETE' | 'SYNC_STATUS' | 'SIGNALED'>;

/** How long (milliseconds) the page works at a time before it lets everything else have its turn. */
export const SLICE_MS = 12;
/** What says whether a shader made in the background is done. three.js warns on the console when it is asked for and missing. */
const IN_BACKGROUND = 'KHR_parallel_shader_compile';
/** The longest (milliseconds) the graphics card is waited for: the picture is then drawn all the same. */
export const CARD_MS = 10000;
const pause = (ms = 0) => new Promise<void>(resolve => { setTimeout(resolve, ms); });

/** Whether a renderer can make shaders ahead (a test's stand-in cannot). */
export const canCompile = (renderer: unknown): renderer is CompileRenderer => {
  const asked = renderer as Partial<CompileRenderer> | null;
  return [asked?.compileAsync, asked?.compile, asked?.initTexture, asked?.getRenderTarget, asked?.setRenderTarget, asked?.getContext].every(f => typeof f === 'function');
};

/** Whether a value is a picture that has come, and not one the graphics card draws itself. */
const isPicture = (value: unknown): value is Texture => {
  const texture = value as (Texture & { isRenderTargetTexture?: boolean, isDepthTexture?: boolean }) | null | undefined;
  return !!texture?.isTexture && !texture.isRenderTargetTexture && !texture.isDepthTexture && !!texture.image;
};

/** The pictures of the materials under `root`, each once: their own, and what was joined to their shaders (`uniformsOf`). */
export function picturesOf(root: Object3D, uniformsOf: (material: unknown) => Record<string, { value?: unknown }> | undefined): Set<Texture> {
  const materials = new Set<object>(), found = new Set<Texture>();
  root.traverse(part => { for (const material of [(part as InstanceType<Three['Mesh']>).material ?? []].flat()) materials.add(material); });
  for (const material of materials)
    for (const value of [...Object.values(material), ...Object.values(uniformsOf(material) ?? {}).map(uniform => uniform.value)]) if (isPicture(value)) found.add(value);
  return found;
}

/** Settles once the graphics card has done all it was given: what is asked of it before then holds the page up. */
async function cardDone(gl: Fences, gone: () => boolean): Promise<void> {
  const fence = gl.fenceSync(gl.SYNC_GPU_COMMANDS_COMPLETE, 0);
  if (!fence) return;
  gl.flush();
  for (let waited = 0; waited < CARD_MS && !gone() && gl.getSyncParameter(fence, gl.SYNC_STATUS) !== gl.SIGNALED; waited += 10) await pause(10);
  gl.deleteSync(fence);
}

/**
 * Settles once all that is under `root` can be drawn without a wait, for `scene`'s lights and into `target` (a shader is
 * another one for the canvas); at once with a renderer that cannot. A `root` that is the scene itself must be the same
 * object, or its lights are counted twice. Everything must be joined to the materials' shaders by now. `gone` says that
 * nobody waits for it any more. `held` is told true while the card only takes the shaders in, and false after: a frame
 * asked for in between would wait for that. `pictures` settles once the last of the materials' pictures has come: the
 * shaders are made meanwhile.
 */
export async function compileAhead(renderer: unknown, root: Object3D, camera: Camera, scene: Object3D, target: unknown, gone: () => boolean = () => false, held?: (on: boolean) => void, pictures?: Promise<unknown>): Promise<void> {
  if (!canCompile(renderer)) return;
  const before = renderer.getRenderTarget();
  let made: Promise<unknown>;
  try {
    renderer.setRenderTarget(target);
    // Without it the shaders are still handed over together, and waited for one at a time below
    const background = renderer.getContext().getSupportedExtensions()?.includes(IN_BACKGROUND);
    made = Promise.resolve(background ? renderer.compileAsync(root, camera, scene) : renderer.compile(root, camera, scene));
  } finally {
    renderer.setRenderTarget(before);
  }
  held?.(true);
  try {
    await cardDone(renderer.getContext(), gone);
  } finally {
    held?.(false);
  }
  await made;
  await pictures;
  // three.js asks each shader for its faults and its inputs when it is first used, and sends each picture when it is first seen
  const uniformsOf = (material: unknown) => (renderer.properties.get(material) as { uniforms?: Record<string, { value?: unknown }> }).uniforms;
  const steps = [...(renderer.info.programs ?? []).map(program => () => { program.getUniforms(); }), ...[...picturesOf(root, uniformsOf)].map(picture => () => renderer.initTexture(picture))];
  let from = performance.now();
  for (const step of steps) {
    if (gone()) return;
    step();
    if (performance.now() - from < SLICE_MS) continue;
    await pause();
    from = performance.now();
  }
  await cardDone(renderer.getContext(), gone);
}

/** One thing under `root` for each shader its materials have that is not among the `seen`, which it then is. */
export function onePerShader(root: Object3D, programOf: (material: unknown) => object | undefined, seen = new WeakSet<object>()): Object3D[] {
  const found: Object3D[] = [];
  root.traverse(part => {
    const material = (part as InstanceType<Three['Mesh']>).material;
    if (!material || Array.isArray(material)) return;
    const program = programOf(material);
    if (!program || seen.has(program)) return;
    seen.add(program);
    found.push(part);
  });
  return found;
}

/**
 * Draws one thing for each shader under `root` out of sight (`draw`), the next once the card is done with the last: a
 * graphics card's driver makes a shader's final code only when it is first drawn with, a tenth of a second or more each,
 * and a first frame that has them all is seconds long. For after compileAhead. `seen` are the shaders drawn with before.
 */
export async function drawAhead(renderer: unknown, root: Object3D, draw: (part: Object3D) => void, gone: () => boolean = () => false, seen?: WeakSet<object>): Promise<void> {
  if (!canCompile(renderer)) return;
  const programOf = (material: unknown) => (renderer.properties.get(material) as { currentProgram?: object }).currentProgram;
  for (const part of onePerShader(root, programOf, seen)) {
    if (gone()) return;
    draw(part);
    await cardDone(renderer.getContext(), gone);
  }
}

/** A piece of each kind three.js draws its own way (alone, one of a set, moved by bones), of one triangle in front of any camera. */
export function standIns(THREE: Three): InstanceType<Three['Mesh']>[] {
  const shape = () => {
    const made = new THREE.BufferGeometry();
    made.setAttribute('position', new THREE.Float32BufferAttribute([0, 0, 0, 1e-6, 0, 0, 0, 1e-6, 0], 3));
    made.setAttribute('normal', new THREE.Float32BufferAttribute([0, 0, 1, 0, 0, 1, 0, 0, 1], 3));
    made.setAttribute('skinIndex', new THREE.Uint8BufferAttribute(new Uint8Array(12), 4));
    made.setAttribute('skinWeight', new THREE.Float32BufferAttribute(new Float32Array(12), 4));
    made.setIndex([0, 1, 2]);
    return made;
  };
  const look = () => new THREE.MeshStandardMaterial({ side: THREE.DoubleSide });
  const bone = new THREE.Bone(), skinned = new THREE.SkinnedMesh(shape(), look());
  skinned.bind(new THREE.Skeleton([bone]));
  const kinds = [new THREE.Mesh(shape(), look()), new THREE.InstancedMesh(shape(), look(), 1), skinned];
  for (const kind of kinds) kind.frustumCulled = false;
  return kinds;
}
