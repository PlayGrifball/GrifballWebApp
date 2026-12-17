/**
 * Small first-person files for the specs, made to the render service's contract with made-up shapes: a rig of a few bones
 * (the eye `b_camera_control` and the weapon root `b_c_root` among them, under a node scaled 2), arms of one triangle, two
 * weapon nodes marked as the render service marks them, and a set of clips that move the eye and the weapon root.
 */

/** A node of a test file: its name, where it is, and its children's names. */
interface Node { name: string, translation?: number[], rotation?: number[], scale?: number[], extras?: Record<string, unknown>, mesh?: boolean, children?: string[] }
/** A clip of a test file: its name, its extras, and each bone's translation keys (times, then x y z a key). */
export interface TestClip { name: string, extras: Record<string, unknown>, moves: Record<string, { times: number[], values: number[] }> }

/** The rig: a node scaled 2 (the render service's is 3.048), facing +X with +Y up, the eye 1 above the root, the hand ahead of it. */
const rig: Node[] = [
  { name: 'rig', scale: [2, 2, 2], children: ['b_pedestal'] },
  { name: 'b_pedestal', children: ['b_camera_control', 'b_r_hand'] },
  // Turned as the game's is: its +X ahead and its +Z up (the rig's +Y)
  { name: 'b_camera_control', translation: [0, 1, 0], rotation: [-Math.SQRT1_2, 0, 0, Math.SQRT1_2] },
  { name: 'b_r_hand', translation: [0.3, 0.5, 0], children: ['b_c_root'] },
  { name: 'b_c_root', children: [] },
];

/** A glTF file with `nodes` (the first is the scene's root, beside any others with no parent), as a data address. */
function file(nodes: Node[], clips: TestClip[] = [], extras: Record<string, unknown> = {}): string {
  const floats: number[] = [0, 0, 0, 1, 0, 0, 0, 1, 0];
  const accessors: unknown[] = [{ bufferView: 0, byteOffset: 0, componentType: 5126, count: 3, type: 'VEC3', min: [0, 0, 0], max: [1, 1, 0] }];
  const add = (values: number[], type: 'SCALAR' | 'VEC3', extra: Record<string, unknown> = {}) => {
    accessors.push({ bufferView: 0, byteOffset: floats.length * 4, componentType: 5126, count: values.length / (type === 'VEC3' ? 3 : 1), type, ...extra });
    floats.push(...values);
    return accessors.length - 1;
  };
  const index = new Map(nodes.map((node, i) => [node.name, i]));
  const animations = clips.map(clip => {
    const samplers: unknown[] = [];
    const channels: unknown[] = [];
    for (const [bone, { times, values }] of Object.entries(clip.moves)) {
      const input = add(times, 'SCALAR', { min: [Math.min(...times)], max: [Math.max(...times)] });
      samplers.push({ input, output: add(values, 'VEC3') });
      channels.push({ sampler: samplers.length - 1, target: { node: index.get(bone), path: 'translation' } });
    }
    return { name: clip.name, extras: clip.extras, samplers, channels };
  });
  const children = new Set(nodes.flatMap(node => node.children ?? []));
  const bytes = new Uint8Array(new Float32Array(floats).buffer);
  const gltf = {
    asset: { version: '2.0' }, scene: 0,
    scenes: [{ nodes: nodes.filter(node => !children.has(node.name)).map(node => index.get(node.name)), extras }],
    nodes: nodes.map(({ name, translation, rotation, scale, extras: marks, mesh, children: kids }) => ({
      name, ...(translation ? { translation } : {}), ...(rotation ? { rotation } : {}), ...(scale ? { scale } : {}), ...(marks ? { extras: marks } : {}),
      ...(mesh ? { mesh: 0 } : {}), ...(kids?.length ? { children: kids.map(kid => index.get(kid)) } : {}),
    })),
    meshes: [{ primitives: [{ attributes: { POSITION: 0 } }] }],
    accessors,
    ...(animations.length > 0 ? { animations } : {}),
    bufferViews: [{ buffer: 0, byteLength: bytes.length }],
    buffers: [{ byteLength: bytes.length, uri: `data:application/octet-stream;base64,${btoa(String.fromCodePoint(...bytes))}` }],
  };
  return `data:model/gltf+json;base64,${btoa(JSON.stringify(gltf))}`;
}

/** A player's arms: the rig, a triangle for the arms, and the hammer and the sword under the weapon root, each at scale 0 until shown. */
export function testArms(eye = true): string {
  const nodes = rig.filter(node => eye || node.name !== 'b_camera_control').map(node => ({
    ...node,
    children: node.name === 'b_c_root' ? ['weapon:Gravity Hammer', 'weapon:Energy Sword'] : node.children?.filter(child => eye || child !== 'b_camera_control'),
  }));
  return file([
    ...nodes,
    { name: 'weapon:Gravity Hammer', scale: [0, 0, 0], extras: { weapon: 'Gravity Hammer' }, mesh: true },
    { name: 'weapon:Energy Sword', scale: [0, 0, 0], extras: { weapon: 'Energy Sword' }, mesh: true },
    { name: 'Arms', mesh: true },
  ]);
}

/** The standard set of test clips: the rest pose, the standing pose, a strike that lifts the eye and swings the weapon root, and a walk's overlay. */
export const testClips: TestClip[] = [
  { name: 'rest', extras: { layer: 'rest', loop: false, duration: 0 }, moves: { b_camera_control: { times: [0], values: [0, 1, 0] }, b_c_root: { times: [0], values: [0, 0, 0] } } },
  { name: 'hold', extras: { layer: 'base', loop: true, duration: 0 }, moves: { b_camera_control: { times: [0], values: [0, 1, 0] }, b_c_root: { times: [0], values: [0, 0, 0.1] } } },
  {
    name: 'melee_strike_1', extras: { layer: 'base', loop: false, duration: 1 },
    moves: { b_camera_control: { times: [0, 1], values: [0, 1, 0, 0, 1.5, 0] }, b_c_root: { times: [0, 1], values: [0, 0, 0.1, 0, 0, 1] } },
  },
  { name: 'moving', extras: { layer: 'overlay', loop: true, duration: 1 }, moves: { b_c_root: { times: [0, 1], values: [0, 0.2, 0, 0, 0.2, 0] } } },
];

/** A weapon class's first-person clips (the standard set unless others are given), with no mesh: the rig alone. */
export function testFirstPersonClips(clips: TestClip[] = testClips): string {
  return file(rig, clips, { firstPerson: true, camera: 'b_camera_control', weaponRoot: 'b_c_root' });
}
