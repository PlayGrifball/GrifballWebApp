/**
 * A court's plain pieces lit in a few drawings instead of one a kind. Sigma Stadium has some 260 kinds of them (blocks,
 * walls, trees far off) that one shader draws, each a drawing of its own only because it has a picture, a color, a
 * roughness and a glow of its own; the page took a third of its frame to say so. Here the pieces whose pictures are of
 * one size are one BatchedMesh: their corners one after another in one shape, their pictures the layers of an array, and
 * their numbers the rows of a picture of numbers that the shader reads by the piece it draws.
 *
 * The look is the same. A picture keeps its pixels and its smaller copies are made of them as before; the numbers are the
 * same 32-bit floats; the shader is the pieces' own with whatever has joined it, given those. The pieces are drawn in the
 * order three.js drew their kinds in, before the coated ones, so where two lie in one plane the same one is seen. Only
 * what the camera may see is drawn (`only`), copy by copy, as gameFarCopies.ts does with sets. A piece may be part of
 * something that comes and goes (a segment of the scoreboard): it is there while that is `visible`.
 *
 * Such pieces of one material that is not a plain one are a batch of their own with that material. A lamp's tube and its
 * coated housing are the very same shape in the same place, and the housing, which glows and is drawn last, hides the
 * tube only while both are placed by the same steps, to the last bit. So a piece whose twin is in no batch stays out too.
 *
 * A piece that is not like the rest (mirrored, coated, of other pictures or corners) is left as it is.
 */
import { plainLook } from './gameFewerShaders';
import { programKeyOf } from './shaderPatch';

type Three = typeof import('three');
type Object3D = InstanceType<Three['Object3D']>;
type Mesh = InstanceType<Three['Mesh']>;
type InstancedMesh = InstanceType<Three['InstancedMesh']>;
type BatchedMesh = InstanceType<Three['BatchedMesh']>;
type Geometry = Mesh['geometry'];
type Attribute = InstanceType<Three['BufferAttribute']>;
type Lit = InstanceType<Three['MeshStandardMaterial']>;
type Material = InstanceType<Three['Material']>;
type Texture = InstanceType<Three['Texture']>;
type Matrix4 = InstanceType<Three['Matrix4']>;
type Box3 = InstanceType<Three['Box3']>;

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
type Numbers = Float32Array | Int16Array | Int8Array | Uint16Array | Uint8Array;
/** How many numbers of a kind fill whole words. */
const wholeWords = (size: number, bytes: number): number => Math.ceil((size * bytes) / 4) * 4 / bytes;
/** A shape's corners by themselves, in whole words as graphics cards read them, whatever row of the file they stood in; with places on a picture for one of the `plain` pieces that has none. */
function plainCorners(THREE: Three, from: Geometry, plain: boolean): Geometry {
  const made = new THREE.BufferGeometry(), { count } = from.getAttribute('position');
  for (const name of Object.keys(from.attributes).sort((a, b) => a.localeCompare(b))) {
    const attribute = from.getAttribute(name) as Attribute & { data?: { array: Numbers, stride: number }, offset?: number }, size = attribute.itemSize;
    const row = attribute.data?.array ?? (attribute.array as Numbers), stride = attribute.data?.stride ?? size, start = attribute.offset ?? 0;
    const wide = wholeWords(size, row.BYTES_PER_ELEMENT), out = new (row.constructor as new (length: number) => Numbers)(count * wide);
    for (let corner = 0; corner < count; corner++) for (let k = 0; k < size; k++) out[corner * wide + k] = row[start + corner * stride + k];
    made.setAttribute(name, new THREE.BufferAttribute(out, wide, attribute.normalized));
  }
  if (plain && !made.hasAttribute('uv')) made.setAttribute('uv', new THREE.BufferAttribute(new Uint16Array(count * 2), 2, true));
  made.setIndex(from.index);
  if (!from.boundingSphere) from.computeBoundingSphere();
  if (!from.boundingBox) from.computeBoundingBox();
  made.boundingSphere = from.boundingSphere;
  made.boundingBox = from.boundingBox;
  return made;
}

/** A piece drawn alone, or a set of them. */
type Pieces = Mesh & Partial<Pick<InstancedMesh, 'isInstancedMesh' | 'count' | 'instanceColor' | 'morphTexture' | 'getMatrixAt'>>;
const countOf = (set: Pieces): number => (set.isInstancedMesh ? set.count! : 1);
/** Where a copy stands in the world. */
const placeOf = (set: Pieces, copy: number, at: Matrix4): Matrix4 => {
  if (!set.isInstancedMesh) return at.copy(set.matrixWorld);
  set.getMatrixAt!(copy, at);
  return at.premultiply(set.matrixWorld);
};

/** What pieces must have in common; `own` is the one material of those that keep it. */
interface Looks { like: string, map: string | null, glow: string | null, own: Material | null }
interface Group extends Looks { sets: Pieces[] }

/** Whether a piece stands still, is solid, and is drawn as any other is. */
function isPlaced(set: Pieces, at: Matrix4): boolean {
  const material = set.material as Lit;
  if ((set as { isSkinnedMesh?: boolean }).isSkinnedMesh || set.matrixAutoUpdate || Array.isArray(material) || !material.isMeshStandardMaterial || material.transparent || !material.depthWrite || !material.depthTest || material.polygonOffset) return false;
  if (!set.visible || !set.frustumCulled || set.renderOrder !== 0 || set.layers.mask !== 1 || set.children.length > 0 || set.instanceColor || set.morphTexture || !set.geometry.index || Object.keys(set.geometry.morphAttributes).length > 0) return false;
  // Which way triangles face is told for a whole drawing
  for (let copy = 0; copy < countOf(set); copy++) if (placeOf(set, copy, at).determinant() <= 0) return false;
  return true;
}
/** How a shape's corners are kept. */
const cornersOf = ({ attributes }: Geometry): string => Object.entries(attributes).map(([name, { array, itemSize, normalized }]) => [name, array.constructor.name, itemSize, normalized].join(':')).sort((a, b) => a.localeCompare(b)).join();

/** What a set must have in common with others to be drawn with them; null when it has to stay as it is. */
function looksOf(set: Pieces, at: Matrix4, comesAndGoes: boolean): Looks | null {
  if (!isPlaced(set, at)) return null;
  const material = set.material as Material, shadows = [set.castShadow, set.receiveShadow];
  if (!plainLook(material)) return comesAndGoes ? { like: [material.uuid, ...shadows, cornersOf(set.geometry)].join('|'), map: null, glow: null, own: material } : null;
  if (material.lightMap || material.bumpMap || material.displacementMap || !cornersFit(set.geometry)) return null;
  const { map, emissiveMap } = material;
  if (!map || !emissiveMap || ![material.roughnessMap, material.metalnessMap, material.aoMap].every(isWhite)) return null;
  const kinds = [map, emissiveMap].map(picture => (isWhite(picture) ? null : kindOfPicture(picture) ?? 'unfit'));
  if (kinds.includes('unfit')) return null;
  const like = [material.side, ...shadows, JSON.stringify(material.defines ?? {}), material.customProgramCacheKey(), material.opacity, material.envMapIntensity, material.aoMapIntensity, material.vertexColors, material.toneMapped, material.fog].join('|');
  return { like, map: kinds[0], glow: kinds[1], own: null };
}

/** Whether two boxes are of one size and place, but for a tenth. */
function sameBox(a: Box3, b: Box3): boolean {
  const slack = a.min.distanceTo(a.max) / 10;
  return a.min.distanceTo(b.min) < slack && a.max.distanceTo(b.max) < slack;
}
/** The groups of enough kinds, without the pieces whose twin stays apart: one of the same place and size would come through them here and there, or no longer. */
function worthIt(THREE: Three, groups: readonly Group[], sets: readonly Pieces[]): Group[] {
  const worth = groups.filter(group => group.sets.length >= WORTH_KINDS), batched = new Set(worth.flatMap(group => group.sets));
  const placeOfOne = (set: Pieces) => (countOf(set) === 1 ? placeOf(set, 0, new THREE.Matrix4()).elements.join() : null);
  const boxOf = (set: Pieces) => {
    if (!set.geometry.boundingBox) set.geometry.computeBoundingBox();
    return set.geometry.boundingBox!;
  };
  const apart = new Map<string, Pieces[]>();
  for (const set of sets) {
    const place = batched.has(set) || [set.material].flat().some(material => material.transparent) ? null : placeOfOne(set);
    if (place) apart.set(place, [...(apart.get(place) ?? []), set]);
  }
  const twins = (set: Pieces) => (apart.get(placeOfOne(set) ?? '') ?? []).some(other => sameBox(boxOf(set), boxOf(other)));
  return worth.map(group => ({ ...group, sets: group.sets.filter(set => !twins(set)) })).filter(group => group.sets.length >= WORTH_KINDS);
}

const fits = (a: string | null, b: string | null) => a === null || b === null || a === b;
/** The sets in as few groups as their pictures' sizes allow: one without a picture goes with any. */
function grouped(sets: readonly Pieces[], partOf: PartOf, THREE: Three): Group[] {
  const at = new THREE.Matrix4(), groups: Group[] = [];
  const known = sets.flatMap(set => {
    const looks = looksOf(set, at, !!partOf(set));
    return looks ? [{ set, looks }] : [];
  });
  const pictures = ({ map, glow }: Looks) => Number(map !== null) + Number(glow !== null);
  for (const { set, looks } of known.sort((a, b) => pictures(b.looks) - pictures(a.looks))) {
    const group = groups.find(g => g.like === looks.like && fits(g.map, looks.map) && fits(g.glow, looks.glow));
    if (group) {
      group.map ??= looks.map;
      group.glow ??= looks.glow;
      group.sets.push(set);
    } else groups.push({ ...looks, sets: [set] });
  }
  return worthIt(THREE, groups, sets);
}

/** Pictures as the layers of an array yet to be filled, read as they were: `fill` has a job for each. */
export function layered(THREE: Three, pictures: readonly Texture[]) {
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
  /** What some pieces are part of, and from which to before which those are. */
  parts: readonly { of: Object3D, from: number, to: number }[],
  /** Which pieces are not there, part of what is not `visible`: neither the camera nor the sun sees them. */
  gone: Uint8Array,
}

/** The pieces' own numbers and pictures, a row a piece, and the material that reads them. */
function looksOfPieces(THREE: Three, materials: readonly Lit[], counts: readonly number[]) {
  const maps = layersOf(materials.map(material => material.map)), glows = layersOf(materials.map(material => material.emissiveMap));
  const mapArray = layered(THREE, maps.all), glowArray = layered(THREE, glows.all), glow = new THREE.Color();
  const rows = materials.flatMap(({ color, emissive, emissiveIntensity, roughness, metalness, map, emissiveMap }, n) => {
    glow.copy(emissive).multiplyScalar(emissiveIntensity);
    const row = [color.r, color.g, color.b, roughness, glow.r, glow.g, glow.b, metalness, maps.layerOf(map), glows.layerOf(emissiveMap), 0, 0];
    return new Array<number[]>(counts[n]).fill(row).flat();
  });
  const looks = new THREE.DataTexture(new Float32Array(rows), TEXELS, rows.length / TEXELS / 4, THREE.RGBAFormat, THREE.FloatType);
  looks.needsUpdate = true;
  const uniforms = { batchMaps: { value: mapArray.array }, batchGlows: { value: glowArray.array }, batchLooks: { value: looks } };
  return { material: batchMaterial(materials[0], uniforms, materials[0].roughnessMap!), pictures: [...maps.all, ...glows.all], fill: (renderer: LayerRenderer) => [...mapArray.fill(renderer), ...glowArray.fill(renderer)] };
}

/** One batch in the place of a group's sets, under `court`. */
function batchOf(THREE: Three, court: Object3D, { sets, own }: Group, partOf: PartOf) {
  // As three.js orders what is solid: by its material first
  const order = [...sets].sort((a, b) => (a.material as Lit).id - (b.material as Lit).id || a.id - b.id);
  const looks = own ? null : looksOfPieces(THREE, order.map(set => set.material as Lit), order.map(countOf)), count = order.reduce((sum, set) => sum + countOf(set), 0);
  const shapes = new Map<Geometry, Geometry>(order.map(set => [set.geometry, set.geometry]));
  for (const shape of shapes.keys()) shapes.set(shape, plainCorners(THREE, shape, !own));
  const corners = [...shapes.values()].reduce((sum, shape) => sum + shape.getAttribute('position').count, 0), indices = [...shapes.values()].reduce((sum, shape) => sum + shape.index!.count, 0);
  const mesh = new THREE.BatchedMesh(count, corners, indices, own ?? looks!.material);
  const ids = new Map([...shapes].map(([shape, plain]) => [shape, mesh.addGeometry(plain)]));
  const from = new Map<Object3D, number>(), spheres = new Float64Array(count * 4), sphere = new THREE.Sphere();
  const inCourt = court.matrixWorld.clone().invert(), at = new THREE.Matrix4();
  const parts: { of: Object3D, from: number, to: number }[] = [];
  let piece = 0;
  for (const set of order) {
    from.set(set, piece);
    const of = partOf(set);
    if (of) parts.push({ of, from: piece, to: piece + countOf(set) });
    for (let copy = 0; copy < countOf(set); copy++, piece++) {
      mesh.addInstance(ids.get(set.geometry)!);
      sphere.copy(set.geometry.boundingSphere!).applyMatrix4(placeOf(set, copy, at));
      spheres.set([sphere.center.x, sphere.center.y, sphere.center.z, sphere.radius], piece * 4);
      mesh.setMatrixAt(piece, at.premultiply(inCourt));
    }
  }
  // Which of them are drawn is told from here (`only`), once a frame and not for each drawing; and in the order they were added
  mesh.perObjectFrustumCulled = mesh.sortObjects = mesh.frustumCulled = false;
  mesh.castShadow = order[0].castShadow;
  mesh.receiveShadow = order[0].receiveShadow;
  // three.js draws what is solid by its material's number, and those with a coating or a rock's layers were made last
  if (!own) mesh.renderOrder = -1;
  mesh.matrixAutoUpdate = false;
  mesh.name = `batch-${order.length}`;
  for (const set of order) set.removeFromParent();
  court.add(mesh);
  mesh.updateMatrixWorld(true);
  const batch: Batch = { mesh, from, spheres, hidden: new Uint8Array(count), held: new Uint8Array(count).fill(1), parts, gone: new Uint8Array(count) };
  return { batch, looks };
}

/** What a piece is part of that comes and goes, if it is. */
type PartOf = (part: Object3D) => Object3D | undefined;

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
 * Batches the plain pieces and sets under a court that has been put in its place, `left` ones aside; `partOf` says which
 * are part of something that comes and goes. To be called when the looks have their white pictures (sameLooks) and before
 * any is drawn. Gives what `farCopies` is to look after, the materials made, and the `jobs` that fill their pictures, to
 * be done before the court shows; null when nothing was batched.
 */
export function batchPieces(THREE: Three, court: Object3D, left: (part: Object3D) => boolean = () => false, partOf: PartOf = () => undefined) {
  // The shader must be the one this knows
  if (!batchedShader(THREE.ShaderLib.standard)) return null;
  court.updateMatrixWorld(true);
  const sets: Pieces[] = [];
  court.traverse(part => { if ((part as Mesh).isMesh && !left(part)) sets.push(part as Pieces); });
  const groups = grouped(sets, partOf, THREE);
  if (groups.length === 0) return null;
  const kept = sourcesUnder(court, new Set(groups.flatMap(group => group.sets)));
  const made = groups.map(group => batchOf(THREE, court, group, partOf));
  /** All sent: the decoded copies go, as each does that is sent by itself (releaseDecodedPictures). Not before, for one may be in several arrays: a tube's color is its glow too. */
  const letGo = () => {
    const sent = new Map(made.flatMap(({ looks }) => looks?.pictures ?? []).map(picture => [picture.source, picture]));
    for (const [source, picture] of sent) if (!kept.has(source)) (picture.onUpdate as ((texture: Texture) => void) | null)?.(picture);
  };
  return {
    batches: made.map(({ batch }) => batch) as readonly Batch[],
    materials: made.flatMap(({ looks }) => (looks ? [looks.material as Material] : [])),
    jobs: (renderer: LayerRenderer) => [...made.flatMap(({ looks }) => looks?.fill(renderer) ?? []), letGo],
  };
}

export type Batches = NonNullable<ReturnType<typeof batchPieces>>;

/** Whether a renderer can draw a batch in one go and fill its pictures (a test's stand-in cannot, nor can an old graphics card: its pieces stay as they are). */
export const canBatch = (renderer: unknown): renderer is LayerRenderer => {
  const asked = renderer as { copyTextureToTexture?: unknown, extensions?: { has?(name: string): boolean } } | null;
  return typeof asked?.copyTextureToTexture === 'function' && asked.extensions?.has?.('WEBGL_multi_draw') === true;
};

/** Looks again at which pieces are there. Whether that has changed: the sun's maps are then not what they were. */
export function partsTurned({ parts, gone }: Batch): boolean {
  let turned = false;
  for (const { of, from, to } of parts) {
    const away = Number(!of.visible);
    if (gone[from] === away) continue;
    gone.fill(away, from, to);
    turned = true;
  }
  return turned;
}

/** Has the pieces `seen` says are to be drawn, of those that are there, and no other, drawn from now on. */
export function only({ mesh, held, gone }: Batch, seen: (piece: number) => number | boolean): void {
  for (let piece = 0; piece < held.length; piece++) {
    const inside = gone[piece] ? 0 : Number(seen(piece));
    if (held[piece] === inside) continue;
    held[piece] = inside;
    mesh.setVisibleAt(piece, inside === 1);
  }
}
