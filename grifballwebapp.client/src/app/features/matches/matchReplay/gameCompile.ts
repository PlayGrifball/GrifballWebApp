/**
 * A model's shaders made, and its pictures sent to the graphics card, before it is first drawn. three.js does both when
 * a material is first seen and waits there and then: a whole court's are some 60 shaders and 160 pictures, and the page
 * stood still for 15 seconds or more. Handed over together, the browser makes the shaders side by side in the background.
 * What else there is to do goes on meanwhile, a little at a time, so the page goes on answering: a picture is sent, or a
 * shader that is done is drawn with once out of sight. That last is for the graphics card's driver, which makes a shader's
 * final code only when it is first drawn with, a tenth of a second or more each: a first frame of them all took seconds.
 */
type Three = typeof import('three');
type Object3D = InstanceType<Three['Object3D']>;
type Texture = InstanceType<Three['Texture']>;
type Camera = InstanceType<Three['Camera']>;

/** What this asks of the renderer: WebGL's own. */
export interface CompileRenderer {
  compile(root: Object3D, camera: Camera, scene: Object3D): unknown;
  initTexture(texture: Texture): void;
  getRenderTarget(): unknown;
  setRenderTarget(target: unknown): void;
  /** What three.js keeps of a material: its shader, and all that reads. */
  properties: { get(material: unknown): unknown };
  getContext(): Fences;
}
/** What tells when the graphics card has done all it was given: WebGL 2's own. */
export type Fences = Pick<WebGL2RenderingContext, 'fenceSync' | 'flush' | 'getSyncParameter' | 'deleteSync' | 'SYNC_GPU_COMMANDS_COMPLETE' | 'SYNC_STATUS' | 'SIGNALED'>;

/** How long (milliseconds) the page works at a time before it lets everything else have its turn. */
export const SLICE_MS = 12;
/** The longest (milliseconds) the graphics card is waited for: the picture is then drawn all the same. */
export const CARD_MS = 10000;
const pause = (ms = 0) => new Promise<void>(resolve => { setTimeout(resolve, ms); });

/** Whether a renderer can make shaders ahead (a test's stand-in cannot). */
export const canCompile = (renderer: unknown): renderer is CompileRenderer => {
  const asked = renderer as Partial<CompileRenderer> | null;
  return [asked?.compile, asked?.initTexture, asked?.getRenderTarget, asked?.setRenderTarget, asked?.getContext].every(f => typeof f === 'function');
};

/** Whether a value is a picture that has come, and not one the graphics card draws itself. */
const isPicture = (value: unknown): value is Texture => {
  const texture = value as (Texture & { isRenderTargetTexture?: boolean, isDepthTexture?: boolean }) | null | undefined;
  return !!texture?.isTexture && !texture.isRenderTargetTexture && !texture.isDepthTexture && !!texture.image;
};

/** The pictures of the materials under `root`, each once: their own, and what was joined to their shaders (`uniformsOf`). */
export function picturesOf(root: Object3D, uniformsOf: (material: unknown) => Record<string, { value?: unknown }> | undefined, of: (material: unknown) => boolean = () => true): Set<Texture> {
  const materials = new Set<object>(), found = new Set<Texture>();
  root.traverse(part => { for (const material of [(part as InstanceType<Three['Mesh']>).material ?? []].flat()) if (of(material)) materials.add(material); });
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

/** A shader as three.js keeps it: whether the browser is done with it (at once where it cannot say), and its inputs, which it is asked for once. */
interface Program { isReady(): boolean, getUniforms(): unknown }
/** What is drawn into what: a pass of its own, whose shaders are made with others'. */
export interface Pass { root: Object3D, target: unknown }
/** What compileAhead does with a shader that is done, and until when. */
export interface Ahead {
  /** Draws one thing out of sight. */
  draw?(part: Object3D): void;
  /** Told true while the card takes the shaders in, and for each such drawing, and false after: anything else asked of the card then waits for it. */
  held?(on: boolean): void;
  /** Whether nobody waits for it any more. */
  gone?(): boolean;
  /** The shaders done with before, which each of these joins once it is. */
  seen?: WeakSet<object>;
  /** Pictures still on their way: when they have `come`, and the materials that wait for them. Their shaders are made meanwhile. */
  later?: { come: Promise<unknown>, waits(material: unknown): boolean };
  /** Passes whose shaders are made too, never drawn here. Handed over apart, the first asked for would wait for all the others: the card takes them in one after the other. */
  passes?: readonly Pass[];
  /** What else is to be done before anything is drawn, once the pictures are sent: one at a time, the page going on between. */
  jobs?: readonly (() => void)[];
}

/** One thing under `root` for each shader its materials have that is not among the `seen`. */
export function onePerShader(root: Object3D, programOf: (material: unknown) => object | undefined, seen = new WeakSet<object>()): Object3D[] {
  const found: Object3D[] = [], mine = new Set<object>();
  root.traverse(part => {
    const material = (part as InstanceType<Three['Mesh']>).material;
    if (!material || Array.isArray(material)) return;
    const program = programOf(material);
    if (!program || seen.has(program) || mine.has(program)) return;
    mine.add(program);
    found.push(part);
  });
  return found;
}

/**
 * Settles once all that is under `root` can be drawn without a wait, for `scene`'s lights and into `target` (a shader is
 * another one for the canvas); at once with a renderer that cannot. A `root` that is the scene itself must be the same
 * object, or its lights are counted twice. Everything must be joined to the materials' shaders by now.
 */
export async function compileAhead(renderer: unknown, root: Object3D, camera: Camera, scene: Object3D, target: unknown, { draw, held, gone = () => false, seen, later, passes = [], jobs = [] }: Ahead = {}): Promise<void> {
  if (!canCompile(renderer)) {
    for (const job of jobs) job();
    return;
  }
  const before = renderer.getRenderTarget();
  try {
    for (const pass of passes) {
      renderer.setRenderTarget(pass.target);
      renderer.compile(pass.root, camera, pass.root);
    }
    renderer.setRenderTarget(target);
    renderer.compile(root, camera, scene);
  } finally {
    renderer.setRenderTarget(before);
  }
  const kept = (material: unknown) => renderer.properties.get(material) as { currentProgram?: Program, uniforms?: Record<string, { value?: unknown }> };
  const materialOf = (part: Object3D) => (part as InstanceType<Three['Mesh']>).material, programOf = (part: Object3D) => kept(materialOf(part)).currentProgram!;
  /** Holds up what asks anything of the card until it is done with what `ask` asks. */
  const alone = async (ask: () => void) => {
    held?.(true);
    try {
      ask();
      await cardDone(renderer.getContext(), gone);
    } finally {
      held?.(false);
    }
  };
  // The card only takes the shaders in: they are made after
  await alone(() => undefined);
  const waits = (material: unknown) => !!later && later.waits(material), uniformsOf = (material: unknown) => kept(material).uniforms;
  const screens = new Set(passes.flatMap(pass => onePerShader(pass.root, material => kept(material).currentProgram, seen)));
  const waiting = [...screens, ...onePerShader(root, material => kept(material).currentProgram, seen)], pictures = [...picturesOf(root, uniformsOf, material => !waits(material))], left = [...jobs];
  let come = !later;
  const coming = later?.come.then(() => {
    come = true;
    pictures.push(...picturesOf(root, uniformsOf, waits));
  });
  /** Whether there was something to do: a shader that is done, else a picture, else a job. */
  const step = async (): Promise<boolean> => {
    const done = waiting.findIndex(part => (come || !waits(materialOf(part))) && programOf(part).isReady());
    if (done < 0) {
      const picture = pictures.shift();
      if (picture) renderer.initTexture(picture);
      const job = picture ? undefined : left.shift();
      job?.();
      return !!(picture ?? job);
    }
    const [part] = waiting.splice(done, 1);
    // three.js asks a shader for its faults and its inputs when it is first used
    programOf(part).getUniforms();
    if (draw && !screens.has(part)) await alone(() => { draw(part); });
    seen?.add(programOf(part));
    return true;
  };
  let from = performance.now();
  while (waiting.length + pictures.length + left.length > 0 || !come) {
    if (gone()) return;
    const busy = await step();
    if (busy && performance.now() - from < SLICE_MS) continue;
    await pause(busy ? 0 : 10);
    from = performance.now();
  }
  await coming;
  await cardDone(renderer.getContext(), gone);
}

/** A piece of each kind three.js draws its own way (alone, one of a set, moved by bones, in a batch; seen from both sides or its front), of one triangle in front of any camera. */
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
  const kinds = [THREE.DoubleSide, THREE.FrontSide].flatMap(side => {
    const look = () => new THREE.MeshStandardMaterial({ side }), skinned = new THREE.SkinnedMesh(shape(), look());
    skinned.bind(new THREE.Skeleton([new THREE.Bone()]));
    const batch = new THREE.BatchedMesh(1, 3, 3, look()), one = shape();
    batch.addInstance(batch.addGeometry(one.deleteAttribute('skinIndex').deleteAttribute('skinWeight')));
    return [new THREE.Mesh(shape(), look()), new THREE.InstancedMesh(shape(), look(), 1), skinned, batch];
  });
  for (const kind of kinds) kind.frustumCulled = false;
  return kinds;
}
