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
  /** Whether nobody waits for it any more. */
  gone?(): boolean;
  /** The shaders done with before, which each of these joins once it is. */
  seen?: WeakSet<object>;
  /** Pictures still on their way: when they have `come`, and the materials that wait for them. Their shaders are made meanwhile. */
  later?: { come: Promise<unknown>, waits(material: unknown): boolean, /** What is to be done then besides, as `jobs` are. */ jobs?(): readonly (() => void)[] };
  /** Passes whose shaders are made too, never drawn here. Handed over apart, the first asked for would wait for all the others: the card takes them in one after the other. */
  passes?: readonly Pass[];
  /** What else is to be done before anything is drawn, once the pictures are sent: one at a time, the page going on between. */
  jobs?: readonly (() => void)[];
  /** How many shaders the card is asked for at a time; all at once without (or 0). A picture asked for meanwhile waits for these alone, but a card that makes them side by side takes longer. */
  few?: number;
  /** How long (milliseconds) the page works at a time before it lets everything else have its turn. */
  slice?: number;
}

/** Asks for the shaders of what is under a part, as they are for `into` and the lights of `lit`. */
const asking = (renderer: CompileRenderer, camera: Camera) => (part: Object3D, into: unknown, lit: Object3D): void => {
  const before = renderer.getRenderTarget();
  try {
    renderer.setRenderTarget(into);
    renderer.compile(part, camera, lit);
  } finally {
    renderer.setRenderTarget(before);
  }
};

/** Asks for the shaders under `root` a part at a time, and goes on once the card is `done` with each `few` new ones. */
async function inGroups(root: Object3D, few: number, ask: (part: Object3D) => void, programOf: (material: unknown) => unknown, done: () => Promise<void>, gone: () => boolean): Promise<void> {
  const asked = new Set<unknown>();
  for (const part of onePerMaterial(root)) {
    if (gone()) return;
    ask(part);
    const before = asked.size;
    for (const material of [(part as InstanceType<Three['Mesh']>).material].flat()) asked.add(programOf(material));
    if (asked.size > before && asked.size % few === 0) await done();
  }
}

/** One thing under `root` for each material: with all of them, every material is there. */
function onePerMaterial(root: Object3D): Object3D[] {
  const known = new Set<unknown>();
  const found: Object3D[] = [];
  root.traverse(part => {
    const materials = [(part as InstanceType<Three['Mesh']>).material ?? []].flat(), fresh = materials.filter(material => !known.has(material));
    fresh.forEach(material => known.add(material));
    if (fresh.length > 0) found.push(part);
  });
  return found;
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

/** What there is to do besides the shaders, for a renderer that makes none ahead. */
async function jobsAlone(jobs: readonly (() => void)[], later: Ahead['later']): Promise<void> {
  for (const job of jobs) job();
  if (!later?.jobs) return;
  await later.come;
  for (const job of later.jobs()) job();
}

/**
 * Settles once all that is under `root` can be drawn without a wait, for `scene`'s lights and into `target` (a shader is
 * another one for the canvas); at once with a renderer that cannot. A `root` that is the scene itself must be the same
 * object, or its lights are counted twice. Everything must be joined to the materials' shaders by now.
 */
export async function compileAhead(renderer: unknown, root: Object3D, camera: Camera, scene: Object3D, target: unknown, { draw, gone = () => false, seen, later, passes = [], jobs = [], few, slice = SLICE_MS }: Ahead = {}): Promise<void> {
  if (!canCompile(renderer)) return jobsAlone(jobs, later);
  const ask = asking(renderer, camera);
  const kept = (material: unknown) => renderer.properties.get(material) as { currentProgram?: Program, uniforms?: Record<string, { value?: unknown }> };
  const materialOf = (part: Object3D) => (part as InstanceType<Three['Mesh']>).material;
  /** The shader each material was asked for: drawn otherwise since (in a frame of the plain court), it has another now. */
  const asked = new Map<unknown, Program>(), shaderOf = (material: unknown) => asked.get(material) ?? kept(material).currentProgram;
  const askFor = (part: Object3D) => {
    ask(part, target, scene);
    part.traverse(one => {
      for (const material of [materialOf(one) ?? []].flat()) {
        const program = kept(material).currentProgram;
        if (program) asked.set(material, program);
      }
    });
  };
  /** Goes on once the card is done with what `ask` asks. */
  const thenDone = async (ask: () => void) => {
    ask();
    await cardDone(renderer.getContext(), gone);
  };
  for (const pass of passes) ask(pass.root, pass.target, pass.root);
  if (few) await inGroups(root, few, askFor, shaderOf, () => thenDone(() => undefined), gone);
  else askFor(root);
  // The card only takes the shaders in: they are made after
  await thenDone(() => undefined);
  const waits = (material: unknown) => !!later && later.waits(material), uniformsOf = (material: unknown) => kept(material).uniforms;
  const screens = new Set(passes.flatMap(pass => onePerShader(pass.root, shaderOf, seen)));
  const waiting = [...screens, ...onePerShader(root, shaderOf, seen)].map(part => ({ part, program: shaderOf(materialOf(part))! })), pictures = [...picturesOf(root, uniformsOf, material => !waits(material))], left = [...jobs];
  let come = !later, drawn = 0;
  const coming = later?.come.then(() => {
    come = true;
    left.push(...later.jobs?.() ?? []);
    pictures.push(...picturesOf(root, uniformsOf, waits));
  });
  /** Whether there was something to do: a shader that is done, else a picture, else a job. */
  const step = async (): Promise<boolean> => {
    const done = waiting.findIndex(({ part, program }) => (come || !waits(materialOf(part))) && program.isReady());
    if (done < 0) {
      const picture = pictures.shift();
      if (picture) renderer.initTexture(picture);
      const job = picture ? undefined : left.shift();
      job?.();
      return !!(picture ?? job);
    }
    const [{ part, program }] = waiting.splice(done, 1);
    // three.js asks a shader for its faults and its inputs when it is first used
    program.getUniforms();
    if (draw && !screens.has(part)) {
      draw(part);
      // As many as are asked for at a time are drawn before the card is waited for
      if (++drawn % (few || 1) === 0) await cardDone(renderer.getContext(), gone);
    }
    seen?.add(program);
    return true;
  };
  let from = performance.now();
  while (waiting.length + pictures.length + left.length > 0 || !come) {
    if (gone()) return;
    const busy = await step();
    if (busy && performance.now() - from < slice) continue;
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
