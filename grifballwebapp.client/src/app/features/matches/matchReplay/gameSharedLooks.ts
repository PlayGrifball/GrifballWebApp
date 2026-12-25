/**
 * The court's rocks, cliffs and coated blocks drawn with a few materials instead of one each. The draws themselves cost the
 * page little: on Sigma Stadium one with the last one's material takes 0.01 ms, one with another's 0.09, for its 70 or
 * so numbers and pictures are gone through again. Its rocks have 8 materials and its coated blocks 15, another map's 23
 * and 34, and a rock's is gone through twice a frame (its relief is drawn for the light too).
 *
 * Here the materials of one shader are one: the numbers they differ in are rows of one list, their pictures layers of
 * arrays, and each piece says which row it is (an attribute of its shape, the same for all its corners and copies). The
 * pieces stay as they are, each its own draw, hidden and left out of the view as before.
 *
 * The picture is the same, to the bit: the same 32-bit numbers, the same pixels with the same smaller copies (only
 * pictures of one size share an array; one of a single pixel is its color), the same draws in the same order
 * (`asBefore`: three.js orders by material, so each piece keeps the place its own material gave it).
 *
 * The numbers are uniforms, not a picture: a fragment shader has room for 16 pictures on Windows and Macs, and these are
 * full. Its room for uniforms (1,024 of four numbers there) is why no more than `most` share one list.
 */
import { COATING_ROAD, coatingArmor, INFINITE_COATING_EXTENSION, onePixel, wearsShared } from '../../players';
import { LayerRenderer, layered } from './gameBatches';
import { reliefOf, RockRelief, setRelief } from './gameRocks';
import { DRAWN_AS, programKeyOf } from './shaderPatch';

type Three = typeof import('three');
type Object3D = InstanceType<Three['Object3D']>;
type Mesh = InstanceType<Three['Mesh']>;
type Geometry = Mesh['geometry'];
type Lit = InstanceType<Three['MeshStandardMaterial']>;
type Material = InstanceType<Three['Material']>;
type Texture = InstanceType<Three['Texture']>;
type Uniforms = Record<string, { value: unknown }>;
interface Shader { uniforms: Uniforms, vertexShader: string, fragmentShader: string }

/** The room the rest of a lit shader's fragment part takes, at most, in uniforms of four numbers. */
const REST = 300;
const PARTS = { 1: '.x', 2: '.xy', 3: '.xyz', 4: '' } as const;
/** A number (or a list) the materials differ in: how many numbers it has, and which of a list's are read (its own order without). */
interface Differs { name: string, size: keyof typeof PARTS, list?: readonly number[] }
/** One of the kinds of material that are shared. */
interface Kind {
  name: string;
  /** How many share one list. */
  most: number;
  numbers: readonly Differs[];
  /** The pictures they differ in, by the names the shader reads them by. */
  pictures: readonly string[];
  /** Those they have in common, or else are not shared. */
  common: readonly string[];
  /** The part of the shader that is left out. */
  without: readonly (readonly [string, string])[];
}

const three = [0, 1, 2];
const ROCK: Kind = {
  name: 'rocks', most: 16, pictures: ['rockWeights', 'normalMap'], common: ['rockPictures'],
  numbers: [
    { name: 'rockFrame', size: 4, list: three }, { name: 'rockBumpsFrame', size: 4, list: three }, { name: 'rockColors', size: 3, list: [0, 1, 2, 3, 4, 5, 6, 7, 8] },
    { name: 'rockLayer', size: 4, list: three }, { name: 'rockOwnStrength', size: 1 },
  ],
  // The normal it gives is not read: a rock's own takes its place
  without: [['#include <normal_fragment_maps>', '']],
};
/** The zones a Forge block's shader reads: its four slots, and the grime. */
const SLOTS = [0, 1, 2, 3, 7];
const FORGE: Kind = {
  name: 'forge', most: 12, pictures: ['cAsg', 'cMask0', 'cBaseNormal'], common: ['cGradients', 'cNormals'],
  numbers: [
    { name: 'cDensity', size: 2 }, { name: 'cOffset', size: 2 }, { name: 'cGlobal', size: 4 }, { name: 'cClip', size: 2 },
    ...([['cLayers', 2], ['cScale', 4], ['cTop', 3], ['cMid', 3], ['cBot', 3], ['cScratchColor', 3], ['cSpec', 4], ['cExtra', 4], ['cForgeSlot', 4], ['cForgeScratch', 3]] as const).map(([name, size]) => ({ name, size, list: SLOTS })),
  ],
  // The armor's part, which reads all eight zones, is another shader's
  without: [[coatingArmor, ''], [COATING_ROAD, 'co = forge(vNormalMapUv, vMapUv);']],
};

/** Where each number begins in a row, and how long that is: the numbers, the pictures' layers, and the color of each that is a single pixel. */
export function rowOf({ numbers, pictures }: Pick<Kind, 'numbers' | 'pictures'>): { at: ReadonlyMap<string, number>, layers: number, length: number } {
  const at = new Map<string, number>();
  let length = 0;
  for (const { name, list } of numbers) {
    at.set(name, length);
    length += list?.length ?? 1;
  }
  return { at, layers: length, length: length + 1 + pictures.length };
}

/** A shader's text without the uniforms of these names. */
export const withoutUniforms = (text: string, names: ReadonlySet<string>): string =>
  text.replace(/^([ \t]*uniform (?:highp |mediump |lowp )?\w+ )([^;]+);/gm, (line, type: string, list: string) => {
    const all = list.split(','), left = all.filter(one => !names.has(/\w+/.exec(one)![0]));
    if (left.length === all.length) return line;
    return left.length > 0 ? `${type}${left.join(',').trim()};` : '';
  });

const VERTEX: readonly (readonly [string, string])[] = [
  ['#include <common>', '#include <common>\nattribute float lookRow;\nflat varying float vLookRow;'],
  ['#include <uv_vertex>', '#include <uv_vertex>\n\tvLookRow = lookRow;'],
];
const START = 'void main() {';

/** A material's shader reading the row its piece names, in place of the numbers and pictures of one material; null when it is not one this was written against. */
export function sharedShader(kind: Kind, { vertexShader, fragmentShader }: Pick<Shader, 'vertexShader' | 'fragmentShader'>): Pick<Shader, 'vertexShader' | 'fragmentShader'> | null {
  if (VERTEX.some(([from]) => !vertexShader.includes(from)) || !fragmentShader.includes(START) || kind.without.some(([from]) => !fragmentShader.includes(from))) return null;
  const { at, layers, length } = rowOf(kind);
  let fragment = kind.without.reduce((text, [from, to]) => text.replace(from, () => to), fragmentShader);
  fragment = withoutUniforms(fragment, new Set([...kind.numbers.map(({ name }) => name), ...kind.pictures]));
  for (const { name, size, list } of kind.numbers) {
    const row = (which: string) => `gameLooks[ gameLookAt + ${at.get(name)}${which} ]${PARTS[size]}`;
    if (!list) fragment = fragment.replace(new RegExp(`\\b${name}\\b`, 'g'), row(''));
    // One named by its number is where that one stands in the row; one counted to is among the first, which are in order
    else fragment = fragment.replace(new RegExp(`\\b${name}\\[([^\\]]+)\\]`, 'g'), (_, which: string) => {
      const named = /^\s*\d+\s*$/.test(which) ? String(list.indexOf(Number(which))) : `( ${which.trim()} )`;
      return row(` + ${named}`);
    });
  }
  kind.pictures.forEach((name, n) => { fragment = fragment.replace(new RegExp(`texture2D\\(\\s*${name}\\s*,`, 'g'), `gameLookPicture${n}(`); });
  const read = kind.pictures.map((_, n) => `uniform highp sampler2DArray gameLookMap${n};
vec4 gameLookPicture${n}( vec2 at ) {
	float layer = gameLooks[ gameLookAt + ${layers} ][ ${n} ];
	// Read whether it has one or not: how far apart two pixels' places are is only known outside a condition
	vec4 found = texture( gameLookMap${n}, vec3( at, max( layer, 0.0 ) ) );
	return layer < 0.0 ? gameLooks[ gameLookAt + ${layers + 1 + n} ] : found;
}`).join('\n');
  const begun = `${START}\n\tgameLookAt = int( vLookRow + 0.5 ) * ${length};`;
  return {
    vertexShader: VERTEX.reduce((text, [from, to]) => text.replace(from, () => to), vertexShader),
    fragmentShader: `flat varying float vLookRow;
uniform vec4 gameLooks[ ${kind.most * length} ];
int gameLookAt;
${read}
${fragment.replace(START, () => begun)}`,
  };
}

/** A number, a vector or a color as four numbers. */
function four(value: unknown): number[] {
  const all = typeof value === 'number' ? [value] : (value as { toArray(): number[] }).toArray();
  return [...all, 0, 0, 0, 0].slice(0, 4);
}

interface Picture { width: number, height: number }
const sizeOf = (texture: Texture): Picture => (texture.image ?? { width: 1, height: 1 }) as Picture;
const single = (texture: Texture): boolean => sizeOf(texture).width === 1 && sizeOf(texture).height === 1;
/** What two pictures must have in common to be layers of one array. */
const pictureKind = (texture: Texture): string => {
  const { width, height } = sizeOf(texture);
  return [width, height, texture.format, texture.type, texture.wrapS, texture.wrapT, texture.magFilter, texture.minFilter, texture.anisotropy, texture.colorSpace, texture.flipY].join();
};

/** A material that is shared, and what it reads. */
interface Own { material: Lit, uniforms: Uniforms }
/** A piece, the material it had, and its shape's row. */
interface Wearer { mesh: Mesh, own: Own, row: { array: ArrayLike<number>, needsUpdate: boolean } }
interface Group { kind: Kind, base: Lit, uniforms: Uniforms, wearers: Wearer[], relief: RockRelief | undefined }

/** What a material is drawn as, and what it reads; null for one that is not shared. */
function ownOf(material: Lit): { kind: Kind, own: Own } | null {
  if (!material.isMeshStandardMaterial || !material.normalMap || material.transparent) return null;
  const relief = reliefOf(material);
  if (relief) return { kind: ROCK, own: { material, uniforms: { ...relief.uniforms, normalMap: { value: relief.own } } } };
  const coating = (material as unknown as { uniforms?: Uniforms }).uniforms;
  return material.userData['coated'] === true && coating?.['cForge']?.value === 1 ? { kind: FORGE, own: { material, uniforms: coating } } : null;
}

/** What materials must have in common to be one, but for the size of their pictures. */
function alike(kind: Kind, { material, uniforms }: Own, mesh: Mesh & { isInstancedMesh?: boolean }): string {
  const { side, map, normalMap, color, emissive, emissiveIntensity, roughness, metalness, envMapIntensity, opacity, fog, toneMapped, vertexColors, defines } = material;
  return [
    kind.name, programKeyOf(material)(), !!mesh.isInstancedMesh, side, map?.channel, normalMap!.channel, color.getHex(), emissive.getHex(), emissiveIntensity, roughness, metalness, envMapIntensity, opacity, fog, toneMapped, vertexColors,
    JSON.stringify(defines ?? {}), ...(kind === ROCK ? [(uniforms['rockPictures'].value as Texture).uuid] : []),
  ].join('|');
}

/** Has a shader read rows: made apart from the sharing, or what that knew (each material's pictures) would live as long as the shader. */
const reading = (kind: Kind, uniforms: Uniforms) => (shader: Shader): void => {
  // A material's own pictures would be sent to the graphics card for nothing
  for (const name of [...kind.pictures.filter(one => one !== 'normalMap'), 'cMask1']) delete shader.uniforms[name];
  Object.assign(shader.uniforms, uniforms);
  Object.assign(shader, sharedShader(kind, shader));
};

/** The material in the place of several like `like`, with whatever has joined that one. */
function baseOf(like: Lit, kind: Kind, uniforms: Uniforms, flat: Texture): Lit {
  const base = like.clone(), joined = like.onBeforeCompile, key = programKeyOf(like), change = reading(kind, uniforms);
  // clone() starts from the material type's own defines: what was put on this one since would be lost
  if (like.defines) base.defines = { ...like.defines };
  // It says that there is such a picture, and through which places it is read
  base.normalMap = flat;
  base.onBeforeCompile = (shader, renderer) => {
    joined.call(base, shader, renderer);
    change(shader as unknown as Shader);
  };
  base.customProgramCacheKey = () => `${key()}|shared-${kind.name}`;
  // Let go of with the court (releaseModel)
  return Object.assign(base, { uniforms });
}
/** Another of the same shader, whatever joins that one since, which reads lists and pictures of its own. */
function anotherOf(base: Lit, uniforms: Uniforms): Lit {
  const made = base.clone();
  if (base.defines) made.defines = { ...base.defines };
  made.userData[DRAWN_AS] = true;
  made.onBeforeCompile = (shader, renderer) => {
    base.onBeforeCompile(shader, renderer);
    Object.assign(shader.uniforms, uniforms);
  };
  made.customProgramCacheKey = () => base.customProgramCacheKey();
  return Object.assign(made, { uniforms });
}

/** Materials whose pictures can be layers of the same arrays: a single pixel goes with any. */
interface Together { owns: Own[], sizes: (string | null)[] }
function sets(kind: Kind, owns: readonly Own[]): Own[][] {
  const made: Together[] = [];
  for (const own of owns) {
    const common = kind.common.map(name => (own.uniforms[name].value as Texture).uuid);
    const pictures = kind.pictures.map(name => own.uniforms[name].value as Texture), sizes = [...common, ...pictures.map(picture => (single(picture) ? null : pictureKind(picture)))];
    const fits = made.find(set => set.owns.length < kind.most && set.sizes.every((size, n) => size === null || sizes[n] === null || size === sizes[n]));
    if (fits) {
      fits.owns.push(own);
      fits.sizes = fits.sizes.map((size, n) => size ?? sizes[n]);
    } else made.push({ owns: [own], sizes });
  }
  return made.map(({ owns: of }) => of);
}

/** The lists and pictures of some materials: a row each, the pictures' arrays, and what fills those. */
function rowsOf(THREE: Three, kind: Kind, owns: readonly Own[]) {
  const { at, layers, length } = rowOf(kind), looks = new Float32Array(kind.most * length * 4), used: Texture[] = [];
  owns.forEach(({ uniforms }, row) => {
    const put = (place: number, value: unknown) => { looks.set(four(value), (row * length + place) * 4); };
    for (const { name, list } of kind.numbers) {
      const { value } = uniforms[name];
      if (list) list.forEach((which, n) => { put(at.get(name)! + n, (value as unknown[])[which]); });
      else put(at.get(name)!, value);
    }
  });
  const uniforms: Uniforms = { gameLooks: { value: looks } }, fills: ((renderer: LayerRenderer) => (() => void)[])[] = [];
  for (const name of kind.common) uniforms[name] = { value: owns[0].uniforms[name].value };
  kind.pictures.forEach((name, n) => {
    const own = owns.map(one => one.uniforms[name].value as Texture), several = [...new Map(own.filter(picture => !single(picture)).map(picture => [picture.source, picture])).values()];
    const order = several.map(picture => picture.source), { array, fill } = layered(THREE, several);
    own.forEach((picture, row) => {
      const from = (row * length + layers) * 4;
      looks[from + n] = order.indexOf(picture.source);
      if (single(picture)) looks.set([...onePixel(picture)].slice(0, 4).map(part => part / 255), from + (1 + n) * 4);
    });
    used.push(...several);
    uniforms[`gameLookMap${n}`] = { value: array };
    fills.push(fill);
  });
  return { uniforms, used, fill: (renderer: LayerRenderer) => fills.flatMap(one => one(renderer)) };
}

/** What every row number is one of: the same for all of a set's copies, however many. */
const COPIES = 1 << 20;
/** A shape with a row number, its corners the very ones it had. */
function shapeWithRow(THREE: Three, shape: Geometry): Geometry {
  const made = new THREE.BufferGeometry();
  for (const [name, attribute] of Object.entries(shape.attributes)) made.setAttribute(name, attribute);
  made.setIndex(shape.index);
  if (!shape.boundingSphere) shape.computeBoundingSphere();
  if (!shape.boundingBox) shape.computeBoundingBox();
  made.boundingSphere = shape.boundingSphere;
  made.boundingBox = shape.boundingBox;
  made.setAttribute('lookRow', new THREE.InstancedBufferAttribute(new Float32Array(1), 1, false, COPIES));
  return made;
}

/** What is drawn; `lookPlace` is where a piece comes among it: where its own material was made. */
interface Drawn { groupOrder: number, renderOrder: number, z: number, id: number, object: { lookPlace?: number }, material: { id: number } }
const placeOf = ({ object, material }: Drawn): number => object.lookPlace ?? material.id;
/** three.js's own order of what is solid, each piece at the place its own material gave it. */
export const asBefore = (a: Drawn, b: Drawn): number =>
  a.groupOrder - b.groupOrder || a.renderOrder - b.renderOrder || placeOf(a) - placeOf(b) || a.z - b.z || a.id - b.id;

/** The pictures of a material, by what they show: its own, and those its shader is given. */
const sourcesOf = (material: Material): unknown[] =>
  [...Object.values(material), ...Object.values((material as unknown as { uniforms?: Uniforms }).uniforms ?? {}).map(uniform => uniform.value)]
    .flatMap(value => ((value as Texture | null)?.isTexture && !single(value as Texture) ? [(value as Texture).source] : []));

/** What this asks of the renderer besides: WebGL's own. */
interface SharingRenderer { capabilities: { maxFragmentUniforms: number }, setOpaqueSort(order: typeof asBefore): void }
/** Whether a renderer can (a test's stand-in cannot). */
export const canShareLooks = (renderer: unknown): renderer is LayerRenderer & SharingRenderer => {
  const asked = renderer as Partial<LayerRenderer & SharingRenderer> | null;
  return typeof asked?.copyTextureToTexture === 'function' && typeof asked.setOpaqueSort === 'function' && (asked.capabilities?.maxFragmentUniforms ?? 0) > 0;
};

/**
 * Shares the materials of the rocks and coated blocks under a court that is lit and gathered, `left` pieces aside; `joined`
 * is told of each material made. The materials are there at once, so their shaders can be made; what the rocks read is put in
 * them by `rocks`, and what the blocks read by `blocks` once their pictures have come. Each gives the jobs that fill the
 * pictures, to be done before anything is drawn. Null when nothing is shared.
 */
export function shareLooks(THREE: Three, renderer: LayerRenderer & SharingRenderer, court: Object3D, joined: (material: Material) => void, left: (part: Object3D) => boolean = () => false) {
  const room = renderer.capabilities.maxFragmentUniforms - REST;
  const found = new Map<string, { kind: Kind, wearers: { mesh: Mesh, own: Own }[] }>();
  /** The pictures of what stays apart: a picture is sent to the graphics card once, by itself or into an array, and then let go of. */
  const apart = new Set<unknown>();
  const stays = (mesh: Mesh) => { for (const material of [mesh.material].flat()) for (const source of sourcesOf(material)) apart.add(source); };
  court.traverse(part => {
    const mesh = part as Mesh & { isBatchedMesh?: boolean };
    if (!mesh.isMesh) return;
    const known = mesh.isBatchedMesh || Array.isArray(mesh.material) || left(mesh) ? null : ownOf(mesh.material as Lit);
    if (!known || known.kind.most * rowOf(known.kind).length > room) {
      stays(mesh);
      return;
    }
    const key = alike(known.kind, known.own, mesh), group = found.get(key) ?? { kind: known.kind, wearers: [] };
    group.wearers.push({ mesh, own: known.own });
    found.set(key, group);
  });
  const groups: Group[] = [], several = [...found.values()].filter(({ wearers }) => {
    if (wearers.some(({ own }) => own.material !== wearers[0].own.material)) return true;
    stays(wearers[0].mesh);
    return false;
  });
  for (const { kind, wearers: all } of several) {
    const wearers = all.filter(({ own }) => kind.pictures.every(name => !apart.has((own.uniforms[name].value as Texture).source)));
    if (new Set(wearers.map(({ own }) => own.material)).size < 2) continue;
    const [{ own: { material } }] = wearers;
    const uniforms: Uniforms = {}, flat = new THREE.DataTexture(new Uint8Array([128, 128, 255, 255]), 1, 1), shapes = new Map<Geometry, Map<Material, Geometry>>();
    flat.needsUpdate = true;
    flat.channel = material.normalMap!.channel;
    // Their places until what they read has come: the shader's text knows them already
    uniforms['gameLooks'] = { value: new Float32Array(kind.most * rowOf(kind).length * 4) };
    kind.pictures.forEach((_, n) => { uniforms[`gameLookMap${n}`] = { value: null }; });
    for (const name of kind.common) uniforms[name] = { value: null };
    const base = baseOf(material, kind, uniforms, flat);
    joined(base);
    const shapeOf = (shape: Geometry, own: Material): Geometry => {
      const rows = shapes.get(shape) ?? new Map<Material, Geometry>();
      shapes.set(shape, rows);
      if (!rows.has(own)) rows.set(own, shapeWithRow(THREE, shape));
      return rows.get(own)!;
    };
    const relief = reliefOf(material);
    groups.push({
      kind, base, uniforms, relief,
      wearers: wearers.map(({ mesh, own }) => {
        mesh.geometry = shapeOf(mesh.geometry, own.material);
        mesh.material = base;
        Object.assign(mesh, { lookPlace: own.material.id });
        if (kind === FORGE) wearsShared(mesh, own.material);
        return { mesh, own, row: mesh.geometry.getAttribute('lookRow') as unknown as Wearer['row'] };
      }),
    });
  }
  if (groups.length === 0) return null;
  renderer.setOpaqueSort(asBefore);

  const settle = ({ kind, base, uniforms, wearers, relief }: Group) => {
    // One whose pictures did not come has its baked look back
    const worn = wearers.filter(({ mesh }) => mesh.material === base), owns = [...new Map(worn.map(({ own }) => [own.material, own])).values()].sort((a, b) => a.material.id - b.material.id);
    return sets(kind, owns).map((some, n) => {
      const rows = rowsOf(THREE, kind, some);
      let look = base;
      if (n === 0) for (const [name, { value }] of Object.entries(rows.uniforms)) uniforms[name].value = value;
      else {
        look = anotherOf(base, rows.uniforms);
        joined(look);
      }
      const read = n === 0 ? uniforms : rows.uniforms;
      if (relief) setRelief(look, { own: base.normalMap!, apart: relief.apart, uniforms: {}, shared: reading(kind, read) });
      for (const { mesh, own, row } of worn) {
        const which = some.findIndex(({ material }) => material === own.material);
        if (which < 0) continue;
        mesh.material = look;
        (row.array as Float32Array)[0] = which;
        row.needsUpdate = true;
      }
      return rows;
    });
  };
  /** A picture may be in several arrays: it goes when all have it. */
  const of = (kind: Kind) => (): (() => void)[] => {
    const rows = groups.filter(group => group.kind === kind).flatMap(settle);
    return [...rows.flatMap(({ fill }) => fill(renderer)), () => { letGo(rows.flatMap(({ used }) => used)); }];
  };
  return { rocks: of(ROCK), blocks: of(FORGE) };
}

/** All sent: the decoded copies go, as each does that is sent by itself. */
function letGo(used: readonly Texture[]): void {
  for (const picture of new Map(used.map(one => [one.source, one])).values()) (picture.onUpdate as ((texture: Texture) => void) | null)?.(picture);
}

export type SharedLooks = NonNullable<ReturnType<typeof shareLooks>>;
/** The name a coating's extension has, for the specs. */
export const SHARED_KINDS = { rocks: ROCK, forge: FORGE, extension: INFINITE_COATING_EXTENSION } as const;
