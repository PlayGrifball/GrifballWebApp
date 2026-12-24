/**
 * A court's plain pieces lit in a few drawings instead of one a kind. Sigma Stadium has some 260 kinds of them (blocks,
 * walls, trees far off) that one shader draws, each a drawing of its own only because it has a picture, a color, a
 * roughness and a glow of its own; the page took a third of its frame to say so. Here the pieces whose pictures are of
 * one size are one BatchedMesh: their corners one after another in one shape, their pictures the layers of an array, and
 * their numbers the rows of a picture of numbers that the shader reads by the piece it draws.
 *
 * The look is the same. A picture keeps its pixels and its smaller copies are made of them as before; the numbers are the
 * same 32-bit floats; the shader is the pieces' own with whatever has joined it, given those. The pieces are drawn in the
 * order three.js drew their kinds in, so where two lie in one plane the same one is seen. Only what the camera may see is
 * drawn (`only`), copy by copy, as gameFarCopies.ts does with sets.
 *
 * A piece that is not like the rest (mirrored, coated, of other pictures or corners) is left as it is.
 */
import { plainLook } from './gameFewerShaders';
import { programKeyOf } from './shaderPatch';

type Three = typeof import('three');
type Object3D = InstanceType<Three['Object3D']>;
type InstancedMesh = InstanceType<Three['InstancedMesh']>;
type BatchedMesh = InstanceType<Three['BatchedMesh']>;
type Geometry = InstanceType<Three['BufferGeometry']>;
type Attribute = InstanceType<Three['BufferAttribute']>;
type Lit = InstanceType<Three['MeshStandardMaterial']>;
type Material = InstanceType<Three['Material']>;
type Texture = InstanceType<Three['Texture']>;
type Matrix4 = InstanceType<Three['Matrix4']>;

interface Shader { uniforms: Record<string, { value: unknown }>, vertexShader: string, fragmentShader: string }
/** What copies a picture into a layer: WebGL's own. */
export interface LayerRenderer { copyTextureToTexture(from: unknown, to: unknown, region: null, place: { x: number, y: number, z: number }): void }

/** Fewer kinds than this are not worth a batch. */
export const WORTH_KINDS = 4;
/** The numbers of a piece, a texel each: its color and roughness, its glow and metal, the layers of its two pictures (-1: none). */
const TEXELS = 3;

/** The piece's own numbers in place of the material's, under the names the shader has for those. */
const FRAGMENT: readonly (readonly [string, string])[] = [
  ['uniform vec3 diffuse;', 'vec3 diffuse;\nuniform mediump sampler2DArray batchMaps, batchGlows;\nuniform highp sampler2D batchLooks;\nflat varying float vBatchPiece;'],
  ['uniform vec3 emissive;', 'vec3 emissive;'],
  ['uniform float roughness;', 'float roughness;'],
  ['uniform float metalness;', 'float metalness;'],
  ['vec4 diffuseColor = vec4( diffuse, opacity );', /* glsl */ `int batchRow = int( vBatchPiece + 0.5 );
	vec4 batchTint = texelFetch( batchLooks, ivec2( 0, batchRow ), 0 ), batchGlow = texelFetch( batchLooks, ivec2( 1, batchRow ), 0 ), batchLayers = texelFetch( batchLooks, ivec2( 2, batchRow ), 0 );
	diffuse = batchTint.rgb;
	roughness = batchTint.a;
	emissive = batchGlow.rgb;
	metalness = batchGlow.a;
	vec4 diffuseColor = vec4( diffuse, opacity );`],
  // Read whether it has one or not: how far apart two pixels' places are is only known outside a condition
  ['#include <map_fragment>', /* glsl */ `vec4 sampledDiffuseColor = texture( batchMaps, vec3( vMapUv, max( batchLayers.x, 0.0 ) ) );
	if ( batchLayers.x >= 0.0 ) diffuseColor *= sampledDiffuseColor;`],
  ['#include <emissivemap_fragment>', /* glsl */ `vec4 emissiveColor = texture( batchGlows, vec3( vEmissiveMapUv, max( batchLayers.y, 0.0 ) ) );
	if ( batchLayers.y >= 0.0 ) totalEmissiveRadiance *= emissiveColor.rgb;`],
];
const VERTEX: readonly (readonly [string, string])[] = [
  ['#include <common>', '#include <common>\nflat varying float vBatchPiece;'],
  ['#include <batching_vertex>', '#include <batching_vertex>\n\tvBatchPiece = getIndirectIndex( gl_DrawID );'],
];
const swapped = (text: string, swaps: readonly (readonly [string, string])[]): string | null => {
  if (swaps.some(([from]) => !text.includes(from))) return null;
  return swaps.reduce((made, [from, to]) => made.replace(from, () => to), text);
};
/** The lit shader reading each piece's own numbers and pictures; null when it is not the one this was written against. */
export function batchedShader({ vertexShader, fragmentShader }: Pick<Shader, 'vertexShader' | 'fragmentShader'>): Pick<Shader, 'vertexShader' | 'fragmentShader'> | null {
  const vertex = swapped(vertexShader, VERTEX), fragment = swapped(fragmentShader, FRAGMENT);
  return vertex && fragment ? { vertexShader: vertex, fragmentShader: fragment } : null;
}

const isWhite = (texture: Texture | null): boolean => texture?.name === 'white';
/** What two pictures must have in common to be layers of one array; null for one that cannot be a layer. */
function kindOfPicture(texture: Texture): string | null {
  const image = texture.image as { width?: number, height?: number } | null;
  if (!image?.width || !image.height || texture.channel !== 0 || !texture.matrix.equals(texture.matrix.clone().identity())) return null;
  return [image.width, image.height, texture.format, texture.type, texture.wrapS, texture.wrapT, texture.magFilter, texture.minFilter, texture.anisotropy, texture.colorSpace, texture.flipY].join();
}

/** The corners' numbers this knows: 16-bit places and turns of 8 bits, both to be scaled, and 16-bit places on the picture (or none). */
function cornersFit({ attributes, index, morphAttributes }: Geometry): boolean {
  const { position, normal, uv } = attributes as Record<string, Attribute | undefined>;
  return !!index && !!position && !!normal && Object.keys(morphAttributes).length === 0
    && position.array instanceof Int16Array && position.normalized && position.itemSize === 3 && normal.array instanceof Int8Array && normal.normalized && normal.itemSize === 3
    && (!uv || (uv.array instanceof Uint16Array && uv.normalized && uv.itemSize === 2));
}
/** A shape's corners by themselves, in whole words as graphics cards read them, whatever row of the file they stood in. */
function plainCorners(THREE: Three, from: Geometry): Geometry {
  const made = new THREE.BufferGeometry(), { count } = from.getAttribute('position');
  const copied = <T extends Int16Array | Int8Array | Uint16Array>(name: string, out: T, size: number, wide: number) => {
    const attribute = from.getAttribute(name) as (Attribute & { data?: { array: T, stride: number }, offset?: number }) | undefined;
    if (attribute) {
      const row = attribute.data?.array ?? attribute.array, stride = attribute.data?.stride ?? size, start = attribute.offset ?? 0;
      for (let corner = 0; corner < count; corner++) for (let k = 0; k < size; k++) out[corner * wide + k] = row[start + corner * stride + k];
    }
    made.setAttribute(name, new THREE.BufferAttribute(out, wide, true));
  };
  copied('position', new Int16Array(count * 4), 3, 4);
  copied('normal', new Int8Array(count * 4), 3, 4);
  copied('uv', new Uint16Array(count * 2), 2, 2);
  made.setIndex(from.index);
  if (!from.boundingSphere) from.computeBoundingSphere();
  if (!from.boundingBox) from.computeBoundingBox();
  made.boundingSphere = from.boundingSphere;
  made.boundingBox = from.boundingBox;
  return made;
}

interface Group { like: string, map: string | null, glow: string | null, sets: InstancedMesh[] }
interface Looks { like: string, map: string | null, glow: string | null }

/** What a set must have in common with others to be drawn with them; null when it has to stay as it is. */
function looksOf(set: InstancedMesh, at: Matrix4): Looks | null {
  const material = set.material as Lit;
  if (!set.isInstancedMesh || Array.isArray(material) || !plainLook(material) || material.transparent || !material.depthWrite || !material.depthTest || material.polygonOffset || material.lightMap || material.bumpMap || material.displacementMap) return null;
  if (!set.visible || !set.frustumCulled || set.renderOrder !== 0 || set.layers.mask !== 1 || set.children.length > 0 || set.instanceColor || set.morphTexture || !cornersFit(set.geometry)) return null;
  // Which way triangles face is told for a whole drawing
  for (let copy = 0; copy < set.count; copy++) {
    set.getMatrixAt(copy, at);
    if (at.premultiply(set.matrixWorld).determinant() <= 0) return null;
  }
  const { map, emissiveMap } = material;
  if (!map || !emissiveMap || ![material.roughnessMap, material.metalnessMap, material.aoMap].every(isWhite)) return null;
  const kinds = [map, emissiveMap].map(picture => (isWhite(picture) ? null : kindOfPicture(picture) ?? 'unfit'));
  if (kinds.includes('unfit')) return null;
  const like = [material.side, set.castShadow, set.receiveShadow, JSON.stringify(material.defines ?? {}), material.customProgramCacheKey(), material.opacity, material.envMapIntensity, material.aoMapIntensity, material.vertexColors, material.toneMapped, material.fog].join('|');
  return { like, map: kinds[0], glow: kinds[1] };
}

const fits = (a: string | null, b: string | null) => a === null || b === null || a === b;
/** The sets in as few groups as their pictures' sizes allow: one without a picture goes with any. */
function grouped(sets: readonly InstancedMesh[], THREE: Three): Group[] {
  const at = new THREE.Matrix4(), groups: Group[] = [];
  const known = sets.flatMap(set => {
    const looks = looksOf(set, at);
    return looks ? [{ set, looks }] : [];
  });
  const pictures = ({ map, glow }: Looks) => Number(map !== null) + Number(glow !== null);
  for (const { set, looks: { like, map, glow } } of known.sort((a, b) => pictures(b.looks) - pictures(a.looks))) {
    const group = groups.find(g => g.like === like && fits(g.map, map) && fits(g.glow, glow));
    if (group) {
      group.map ??= map;
      group.glow ??= glow;
      group.sets.push(set);
    } else groups.push({ like, map, glow, sets: [set] });
  }
  return groups.filter(({ sets: of }) => of.length >= WORTH_KINDS);
}

/** Pictures as the layers of an array yet to be filled, read as they were: `fill` has a job for each. */
function layered(THREE: Three, pictures: readonly Texture[], shared: (texture: Texture) => boolean) {
  const [first] = pictures as readonly (Texture | undefined)[], { width, height } = (first?.image ?? { width: 1, height: 1 }) as { width: number, height: number };
  const array = new THREE.DataArrayTexture(null, width, height, Math.max(pictures.length, 1));
  if (first) {
    for (const name of ['wrapS', 'wrapT', 'magFilter', 'minFilter', 'anisotropy', 'colorSpace', 'format', 'type', 'flipY'] as const) Object.assign(array, { [name]: first[name] });
    array.generateMipmaps = first.generateMipmaps;
  }
  array.name = 'batch-pictures';
  array.mipmapsAutoUpdate = false;
  // Its room is made on the graphics card, and nothing sent there: the pictures come one by one
  array.source.dataReady = false;
  array.needsUpdate = true;
  const fill = (renderer: LayerRenderer) => pictures.map((picture, layer) => () => {
    // The smaller copies are made once, when all are there
    array.mipmapsAutoUpdate = layer === pictures.length - 1;
    renderer.copyTextureToTexture(picture, array, null, { x: 0, y: 0, z: layer });
    // Sent: its decoded copy goes, as one that is sent by itself has it (releaseDecodedPictures)
    if (!shared(picture)) (picture.onUpdate as ((texture: Texture) => void) | null)?.(picture);
  });
  return { array, fill };
}

/** The pieces' material: `like` with whatever has joined it, its numbers and pictures the pieces' own. Apart from the joining, or what that knew would live as long as this. */
function batchMaterial(like: Lit, uniforms: Shader['uniforms'], white: Texture): Lit {
  const look = like.clone(), joined = like.onBeforeCompile, key = programKeyOf(like);
  // clone() starts from the material type's own defines: what was put on this one since would be lost
  if (like.defines) look.defines = { ...like.defines };
  look.name = 'batch';
  // It says that there are such pictures, and through which places they are read. White for the rest says nothing
  look.map = look.emissiveMap = white;
  look.roughnessMap = look.metalnessMap = null;
  look.onBeforeCompile = (shader, renderer) => {
    Object.assign(shader.uniforms, uniforms);
    Object.assign(shader, batchedShader(shader));
    joined.call(look, shader, renderer);
  };
  look.customProgramCacheKey = () => `${key()}|batch`;
  // Let go of with the court (releaseModel)
  Object.assign(look, { uniforms });
  return look;
}

/** Each picture once, by what it shows, and which layer a material's is (-1: white). */
function layersOf(pictures: readonly (Texture | null)[]) {
  const bySource = new Map<unknown, Texture>();
  for (const picture of pictures) if (picture && !isWhite(picture) && !bySource.has(picture.source)) bySource.set(picture.source, picture);
  const order = [...bySource.keys()];
  return { all: [...bySource.values()], layerOf: (picture: Texture | null) => order.indexOf(picture?.source) };
}

/** A set's copies in a batch: which it begins at. */
export interface Batch {
  mesh: BatchedMesh, from: ReadonlyMap<Object3D, number>,
  /** Each piece's sphere in the world, four numbers a piece (its middle, its radius). */
  spheres: Float64Array,
  hidden: Uint8Array, held: Uint8Array,
}

/** One batch in the place of a group's sets, under `court`. */
function batchOf(THREE: Three, court: Object3D, sets: readonly InstancedMesh[], shared: (texture: Texture) => boolean) {
  // As three.js orders what is solid: by its material first
  const order = [...sets].sort((a, b) => (a.material as Lit).id - (b.material as Lit).id || a.id - b.id);
  const materials = order.map(set => set.material as Lit), count = order.reduce((sum, set) => sum + set.count, 0);
  const shapes = new Map<Geometry, Geometry>(order.map(set => [set.geometry, set.geometry]));
  for (const shape of shapes.keys()) shapes.set(shape, plainCorners(THREE, shape));
  const corners = [...shapes.values()].reduce((sum, shape) => sum + shape.getAttribute('position').count, 0), indices = [...shapes.values()].reduce((sum, shape) => sum + shape.index!.count, 0);
  const maps = layersOf(materials.map(material => material.map)), glows = layersOf(materials.map(material => material.emissiveMap));
  const mapArray = layered(THREE, maps.all, shared), glowArray = layered(THREE, glows.all, shared);
  const rows = new Float32Array(TEXELS * 4 * count);
  const looks = new THREE.DataTexture(rows, TEXELS, count, THREE.RGBAFormat, THREE.FloatType);
  const uniforms = { batchMaps: { value: mapArray.array }, batchGlows: { value: glowArray.array }, batchLooks: { value: looks } };
  const mesh = new THREE.BatchedMesh(count, corners, indices, batchMaterial(materials[0], uniforms, materials[0].roughnessMap!));
  const ids = new Map([...shapes].map(([shape, plain]) => [shape, mesh.addGeometry(plain)]));
  const from = new Map<Object3D, number>(), spheres = new Float64Array(count * 4), sphere = new THREE.Sphere();
  const inCourt = court.matrixWorld.clone().invert(), at = new THREE.Matrix4(), glow = new THREE.Color();
  let piece = 0;
  for (const [n, set] of order.entries()) {
    const { color, emissive, emissiveIntensity, roughness, metalness, map, emissiveMap } = materials[n];
    from.set(set, piece);
    for (let copy = 0; copy < set.count; copy++, piece++) {
      mesh.addInstance(ids.get(set.geometry)!);
      set.getMatrixAt(copy, at);
      sphere.copy(set.geometry.boundingSphere!).applyMatrix4(at.premultiply(set.matrixWorld));
      spheres.set([sphere.center.x, sphere.center.y, sphere.center.z, sphere.radius], piece * 4);
      mesh.setMatrixAt(piece, at.premultiply(inCourt));
      glow.copy(emissive).multiplyScalar(emissiveIntensity);
      rows.set([color.r, color.g, color.b, roughness, glow.r, glow.g, glow.b, metalness, maps.layerOf(map), glows.layerOf(emissiveMap), 0, 0], piece * TEXELS * 4);
    }
  }
  looks.needsUpdate = true;
  // Which of them are drawn is told from here (`only`), once a frame and not for each drawing; and in the order they were added
  mesh.perObjectFrustumCulled = mesh.sortObjects = mesh.frustumCulled = false;
  mesh.castShadow = order[0].castShadow;
  mesh.receiveShadow = order[0].receiveShadow;
  mesh.matrixAutoUpdate = false;
  mesh.name = `batch-${order.length}`;
  for (const set of order) set.removeFromParent();
  court.add(mesh);
  mesh.updateMatrixWorld(true);
  const batch: Batch = { mesh, from, spheres, hidden: new Uint8Array(count), held: new Uint8Array(count).fill(1) };
  return { batch, like: materials[0], fill: (renderer: LayerRenderer) => [...mapArray.fill(renderer), ...glowArray.fill(renderer)] };
}

/** The pictures of whatever is still under `court`: not to be let go of with the pieces'. */
function sourcesUnder(court: Object3D, but: ReadonlySet<Object3D>): Set<unknown> {
  const kept = new Set<unknown>();
  court.traverse(part => {
    if (but.has(part)) return;
    for (const material of [(part as { material?: Material | Material[] }).material ?? []].flat())
      for (const value of Object.values(material)) if ((value as Texture | null)?.isTexture) kept.add((value as Texture).source);
  });
  return kept;
}

/**
 * Batches the plain sets under a court that has been put in its place, `left` ones aside. To be called when the looks have
 * their white pictures (sameLooks) and before any is drawn. Gives what `farCopies` is to look after, the materials made,
 * and the `jobs` that fill their pictures, to be done before the court shows; null when nothing was batched.
 */
export function batchPieces(THREE: Three, court: Object3D, left: (part: Object3D) => boolean = () => false) {
  // The shader must be the one this knows
  if (!batchedShader(THREE.ShaderLib.standard)) return null;
  court.updateMatrixWorld(true);
  const sets: InstancedMesh[] = [];
  court.traverse(part => { if ((part as InstancedMesh).isInstancedMesh && !left(part)) sets.push(part as InstancedMesh); });
  const groups = grouped(sets, THREE);
  if (groups.length === 0) return null;
  const kept = sourcesUnder(court, new Set(groups.flatMap(group => group.sets)));
  const made = groups.map(group => batchOf(THREE, court, group.sets, texture => kept.has(texture.source)));
  return {
    batches: made.map(({ batch }) => batch) as readonly Batch[],
    materials: made.map(({ batch }) => batch.mesh.material as Material),
    jobs: (renderer: LayerRenderer) => made.flatMap(({ fill }) => fill(renderer)),
  };
}

export type Batches = NonNullable<ReturnType<typeof batchPieces>>;

/** Whether a renderer can draw a batch in one go and fill its pictures (a test's stand-in cannot, nor can an old graphics card: its pieces stay as they are). */
export const canBatch = (renderer: unknown): renderer is LayerRenderer => {
  const asked = renderer as { copyTextureToTexture?: unknown, extensions?: { has?(name: string): boolean } } | null;
  return typeof asked?.copyTextureToTexture === 'function' && asked.extensions?.has?.('WEBGL_multi_draw') === true;
};

/** Has the pieces `seen` says are to be drawn, and no other, drawn from now on. */
export function only({ mesh, held }: Batch, seen: (piece: number) => number | boolean): void {
  for (let piece = 0; piece < held.length; piece++) {
    const inside = Number(seen(piece));
    if (held[piece] === inside) continue;
    held[piece] = inside;
    mesh.setVisibleAt(piece, inside === 1);
  }
}
