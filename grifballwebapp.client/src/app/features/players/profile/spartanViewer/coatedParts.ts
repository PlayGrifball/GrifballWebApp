/**
 * A Spartan's coated parts lit in a few drawings instead of one each. The game coats a body in 20 to 30 parts, each with
 * pictures and numbers of its own (infiniteCoating.ts), and each part was a drawing with a dozen lists of numbers sent
 * before it. Here the parts whose pictures are of one size are one mesh with one material: their pictures are the layers
 * of two arrays, their numbers the rows of a picture of numbers, and every corner says which part it is of.
 *
 * The look is the same. A part's pictures keep their pixels and are read at the same places with the same smaller copies;
 * its numbers are the same 32-bit floats; the shader is the coating's own, given that part's. A picture a part has not got
 * (a mask, mostly: one pixel of one color) is a layer of that color. Pictures of another size make another group.
 *
 * Given the scene's pictures (sharedPictures.ts), the layers are the whole scene's, each picture there once whoever wears it.
 */
import { dropOnUpload, INFINITE_COATING_EXTENSION, inRows, patchCoatingShader, patchGrimeVertex, ZONES } from './infiniteCoating';
import { Placed, SharedPictures } from './sharedPictures';

type Three = typeof import('three');
type Object3D = InstanceType<Three['Object3D']>;
type Mesh = InstanceType<Three['Mesh']>;
type SkinnedMesh = InstanceType<Three['SkinnedMesh']>;
type Geometry = Mesh['geometry'];
type Attribute = InstanceType<Three['BufferAttribute']>;
type Texture = InstanceType<Three['Texture']>;
type Standard = InstanceType<Three['MeshStandardMaterial']>;
type Uniforms = Record<string, { value: unknown }>;
type Vector = { toArray(): number[] };
type Numbers = Float32Array | Int8Array | Int16Array | Uint8Array | Uint16Array;

/** The part's pictures that are read at one size: layers of the first array. */
const MASKS = ['cAsg', 'cMask0', 'cMask1'] as const;
/** A zone's numbers, one texel each, in the order they stand in a part's row. */
const PER_ZONE = [
  ['cLayers', 'vec2', 'xy'], ['cScale', 'vec4', 'xyzw'], ['cTop', 'vec3', 'rgb'], ['cMid', 'vec3', 'rgb'], ['cBot', 'vec3', 'rgb'],
  ['cScratchColor', 'vec3', 'rgb'], ['cSpec', 'vec4', 'xyzw'], ['cExtra', 'vec4', 'xyzw'],
] as const;
/** The texels of a part's row: its zones', its density and offset, its amounts, and which layers its pictures are (parts share some). */
export const ROW = PER_ZONE.length * ZONES + 3;

/** The coating's uniforms that differ by part, as what is read for this one. */
const DECLARED: readonly (readonly [string, string])[] = [
  ['uniform sampler2D cAsg, cMask0, cMask1, cBaseNormal;', 'uniform sampler2DArray cMasks, cBaseNormals;\nuniform highp sampler2D cNumbers;\nflat varying float vCoatedPart;\nvec4 coatedLayers;'],
  ['uniform vec2 cDensity, cOffset;', 'vec2 cDensity, cOffset;'],
  ['uniform vec4 cGlobal;', 'vec4 cGlobal;'],
  ...PER_ZONE.map(([name, type]) => [name, type] as const).filter(([name]) => !['cMid', 'cBot', 'cScratchColor'].includes(name)).map(([name, type]): [string, string] => {
    const line = name === 'cTop' ? `cTop[${ZONES}], cMid[${ZONES}], cBot[${ZONES}], cScratchColor[${ZONES}];` : `${name}[${ZONES}];`;
    return [`uniform ${type} ${line}`, `${type} ${line}`];
  }),
];
/** Reads the part's row before anything of the coating is asked for. */
const READ = /* glsl */ `int coatedRow = int(vCoatedPart + 0.5);
  for (int k = 0; k < ${ZONES}; k++) {
${PER_ZONE.map(([name, , parts], at) => `    ${name}[k] = texelFetch(cNumbers, ivec2(k * ${PER_ZONE.length} + ${at}, coatedRow), 0).${parts};`).join('\n')}
  }
  vec4 coatedPlace = texelFetch(cNumbers, ivec2(${ROW - 3}, coatedRow), 0);
  cDensity = coatedPlace.xy;
  cOffset = coatedPlace.zw;
  cGlobal = texelFetch(cNumbers, ivec2(${ROW - 2}, coatedRow), 0);
  coatedLayers = texelFetch(cNumbers, ivec2(${ROW - 1}, coatedRow), 0);
`;

/** The coating's fragment shader reading each corner's own part; null when it is not the one this was written against. */
export function partsFragment(coated: string): string | null {
  const swaps: (readonly [string, string])[] = [
    ...DECLARED,
    ...MASKS.map((name, at): [string, string] => [`texture2D(${name}, uv)`, `texture(cMasks, vec3(uv, coatedLayers.${'xyz'[at]}))`]),
    ['texture2D(cBaseNormal, uv)', 'texture(cBaseNormals, vec3(uv, coatedLayers.w))'],
  ];
  let made = coated;
  for (const [from, to] of swaps) {
    if (!made.includes(from)) return null;
    made = made.replaceAll(from, to);
  }
  const start = '  Coating co;';
  const at = made.indexOf(start) < 0 ? 'Coating co;' : start;
  return made.includes(at) ? made.replace(at, `${READ}${at}`) : null;
}

/** The vertex shader handing on which part a corner is of. */
export const partsVertex = (vertexShader: string): string => vertexShader
  .replace('#include <common>', '#include <common>\nattribute float coatedPart;\nflat varying float vCoatedPart;')
  .replace('#include <uv_vertex>', '#include <uv_vertex>\nvCoatedPart = coatedPart;');

interface Picture { width: number, height: number }
const sizeOf = (texture: Texture): Picture => texture.image as Picture;
const single = (texture: Texture): boolean => sizeOf(texture).width === 1 && sizeOf(texture).height === 1;
const uniformsOf = (mesh: Mesh): Uniforms => (mesh.material as unknown as { uniforms: Uniforms }).uniforms;
const picture = (mesh: Mesh, name: string): Texture => uniformsOf(mesh)[name].value as Texture;

/** Whether a mesh wears a coating that can be drawn with others': an armor's, not a court's Forge block. */
function coatedPart(part: Object3D): part is Mesh {
  const mesh = part as Mesh, material = mesh.material as Standard | undefined;
  return !!mesh.isMesh && !!material && !Array.isArray(material) && material.userData['coated'] === true && uniformsOf(mesh)['cForge'].value === 0
    && !!mesh.geometry.index && mesh.children.length === 0 && Object.keys(mesh.geometry.morphAttributes).length === 0;
}

/** Whether a part is a light model's weapon's, or moved by bones: an unmarked model's weapons are shown and hidden part by part, so theirs stay apart. */
function staysTogether(mesh: Mesh): boolean {
  if ((mesh as SkinnedMesh).isSkinnedMesh) return true;
  for (let holder = mesh.parent; holder; holder = holder.parent) if (typeof holder.userData['weapon'] === 'string') return true;
  return false;
}

/** The size of a part's masks, or null when they are of several: a mask of one pixel goes with any. */
function maskSize(mesh: Mesh): Picture | null {
  const real = MASKS.map(name => picture(mesh, name)).filter(texture => !single(texture)).map(sizeOf);
  const [first] = real;
  return first && real.every(({ width, height }) => width === first.width && height === first.height) ? first : null;
}

/** What parts must have in common to be one mesh: their holder, place, skeleton, the arrays of their swatches, their pictures' sizes and how their corners are kept. */
function groupOf(mesh: Mesh): string | null {
  const size = maskSize(mesh), normal = picture(mesh, 'cBaseNormal');
  if (!size || single(normal) || !mesh.parent || !staysTogether(mesh)) return null;
  const { width, height } = sizeOf(normal), material = mesh.material as Standard;
  const corners = Object.entries(mesh.geometry.attributes).map(([name, a]) => `${name}:${a.array.constructor.name}${a.itemSize}${a.normalized}`).sort((a, b) => a.localeCompare(b));
  return [
    mesh.parent.uuid, ...mesh.matrix.elements, (mesh as SkinnedMesh).skeleton?.uuid ?? '', material.side, material.normalMap?.channel, material.map?.channel,
    picture(mesh, 'cGradients').uuid, picture(mesh, 'cNormals').uuid, size.width, size.height, width, height, mesh.visible, mesh.layers.mask, ...corners,
  ].join();
}

/** The parts' corners, one after another, and which part each is of. */
export function joinedCorners(THREE: Three, parts: readonly Geometry[]): Geometry {
  const made = new THREE.BufferGeometry(), counts = parts.map(part => part.getAttribute('position').count), total = counts.reduce((a, b) => a + b, 0);
  for (const name of Object.keys(parts[0].attributes)) {
    const { itemSize, normalized, array } = parts[0].getAttribute(name);
    const out = new (array.constructor as new (length: number) => Numbers)(total * itemSize);
    let to = 0;
    for (const part of parts) {
      const attribute = part.getAttribute(name) as Attribute & { data?: { array: Numbers, stride: number }, offset?: number };
      const from = attribute.data?.array ?? (attribute.array as Numbers), stride = attribute.data?.stride ?? itemSize, start = attribute.offset ?? 0;
      for (let corner = 0; corner < attribute.count; corner++) for (let k = 0; k < itemSize; k++) out[to++] = from[start + corner * stride + k];
    }
    made.setAttribute(name, new THREE.BufferAttribute(out, itemSize, normalized));
  }
  made.setAttribute('coatedPart', new THREE.BufferAttribute(Float32Array.from(counts.flatMap((count, part) => new Array<number>(count).fill(part))), 1));
  const index: number[] = [];
  let before = 0;
  parts.forEach((part, at) => {
    for (let i = 0; i < part.index!.count; i++) index.push(before + part.index!.getX(i));
    before += counts[at];
  });
  made.setIndex(index);
  return made;
}

/** A part's row of numbers; `layers` are its pictures', the masks' and then the normal map's. */
export function rowOf(uniforms: Uniforms, layers: readonly number[]): Float32Array {
  const row = new Float32Array(ROW * 4), values = (name: string, k: number) => (uniforms[name].value as Vector[])[k].toArray();
  for (let k = 0; k < ZONES; k++) PER_ZONE.forEach(([name], at) => row.set(values(name, k), (k * PER_ZONE.length + at) * 4));
  row.set([...(uniforms['cDensity'].value as Vector).toArray(), ...(uniforms['cOffset'].value as Vector).toArray()], (ROW - 3) * 4);
  row.set((uniforms['cGlobal'].value as Vector).toArray(), (ROW - 2) * 4);
  row.set(layers, (ROW - 1) * 4);
  return row;
}

/** Reads pictures of one size, their pixels as they are; one of a single pixel fills the size with its color. */
function reader({ width, height }: Picture): (texture: Texture) => Uint8Array | Uint8ClampedArray {
  const draw = new OffscreenCanvas(width, height).getContext('2d', { willReadFrequently: true })!;
  return texture => {
    if (single(texture)) {
      const [pixel] = new Uint32Array(Uint8Array.from(onePixel(texture)).buffer);
      return new Uint8Array(new Uint32Array(width * height).fill(pixel).buffer);
    }
    draw.clearRect(0, 0, width, height);
    draw.drawImage(texture.image as CanvasImageSource, 0, 0);
    return draw.getImageData(0, 0, width, height).data;
  };
}

/** Pictures of one size as the layers of an array, read as `like` is. A pause between two, so the page goes on. */
async function layersOf(THREE: Three, pictures: readonly Texture[], { width, height }: Picture, like: Texture) {
  const data = new Uint8Array(width * height * 4 * pictures.length), pixels = reader({ width, height });
  for (const [layer, texture] of pictures.entries()) {
    data.set(pixels(texture), layer * width * height * 4);
    if (layer % 4 === 3) await new Promise<void>(resolve => { setTimeout(resolve); });
  }
  const array = new THREE.DataArrayTexture(data, width, height, pictures.length);
  array.wrapS = like.wrapS;
  array.wrapT = like.wrapT;
  array.minFilter = THREE.LinearMipmapLinearFilter;
  array.magFilter = THREE.LinearFilter;
  array.anisotropy = like.anisotropy;
  array.generateMipmaps = array.needsUpdate = true;
  dropOnUpload(array);
  return array;
}

/** The color of a picture of one pixel. */
function onePixel(texture: Texture): Uint8ClampedArray | Uint8Array {
  const { data } = texture.image as { data?: Uint8Array };
  if (data) return data;
  const draw = new OffscreenCanvas(1, 1).getContext('2d', { willReadFrequently: true })!;
  draw.drawImage(texture.image as CanvasImageSource, 0, 0);
  return draw.getImageData(0, 0, 1, 1).data;
}

/**
 * The material of parts drawn as one, looking as `like` does. Made apart from the joining: what its shader is changed
 * with would keep all that the joining knew (every part's mesh and pictures) for as long as the material lives. `shared`
 * are the scene's arrays, which are not the material's to let go of.
 */
function partsMaterial(THREE: Three, like: Standard, uniforms: Uniforms, shared: Uniforms = {}): Standard {
  const look = new THREE.MeshStandardMaterial({ name: like.name, side: like.side, map: like.map, normalMap: like.map!.clone() });
  // It only says which set the parts' own pictures are read through, as theirs did
  look.normalMap!.channel = like.normalMap!.channel;
  look.onBeforeCompile = shader => {
    Object.assign(shader.uniforms, inRows(uniforms), shared);
    shader.vertexShader = partsVertex(patchGrimeVertex(shader.vertexShader));
    shader.fragmentShader = partsFragment(patchCoatingShader(shader.fragmentShader))!;
  };
  look.customProgramCacheKey = () => `${INFINITE_COATING_EXTENSION}|parts`;
  // Released with the model, as one part's are (releaseModel). Not marked `coated`: that is one part
  (look as unknown as { uniforms: Uniforms }).uniforms = uniforms;
  if (Object.keys(shared).length > 0) inScene.set(look, shared);
  return look;
}

/** The scene's arrays a joined material reads. */
const inScene = new WeakMap<Standard, Uniforms>();
const known = new WeakMap<object, number>();
let numbered = 0;
const numberOf = (thing: object): number => {
  if (!known.has(thing)) known.set(thing, numbered++);
  return known.get(thing)!;
};

/** What joined meshes of several bodies must have in common to be drawn with one material (coatedCrowd); null for one that reads arrays of its own. */
export function coatedKind(mesh: Mesh): string | null {
  const look = mesh.material as Standard, shared = Array.isArray(look) ? undefined : inScene.get(look);
  if (!shared) return null;
  const { cFrames, cForge, cClip } = uniformsOf(mesh);
  return [...Object.values(shared).map(numberOf), look.side, look.map!.channel, look.normalMap!.channel, cFrames.value, cForge.value, ...(cClip.value as Vector).toArray()].join();
}

/** One material for joined meshes of one `coatedKind`, and where each one's parts begin in it: their numbers follow one another. */
export function coatedCrowd(THREE: Three, meshes: readonly Mesh[]): { material: Standard, from: number[] } {
  const rows = meshes.map(mesh => picture(mesh, 'cNumbers').image as Picture & { data: Float32Array }), total = rows.reduce((sum, { height }) => sum + height, 0);
  const all = new Float32Array(ROW * 4 * total), from: number[] = [];
  let at = 0;
  for (const { data, height } of rows) {
    all.set(data, at * ROW * 4);
    from.push(at);
    at += height;
  }
  const numbers = new THREE.DataTexture(all, ROW, total, THREE.RGBAFormat, THREE.FloatType);
  numbers.needsUpdate = true;
  const look = meshes[0].material as Standard;
  const material = partsMaterial(THREE, look, { ...uniformsOf(meshes[0]), cNumbers: { value: numbers } }, inScene.get(look));
  material.userData['coatedParts'] = total;
  return { material, from };
}

/** The arrays a joined mesh reads, and what each part's pictures and swatches are in them. */
interface Arrays {
  own: Uniforms;
  /** The scene's (sharedPictures.ts), given back by `release`. */
  shared?: Uniforms;
  release?: () => void;
  mask: (texture: Texture) => number;
  normal: (texture: Texture) => number;
  /** A swatch's layer now, by its layer in the model's array. */
  gradient?: (layer: number) => number;
  bump?: (layer: number) => number;
}

/** Each picture once, by what it shows: parts share some, and most have the same empty mask. */
const picturesOf = (parts: readonly Mesh[], names: readonly string[]): Texture[] =>
  [...new Map(parts.flatMap(part => names.map(name => picture(part, name))).map(texture => [texture.source, texture])).values()];
/** Which layer a picture is, given each one's. */
const layerIn = (pictures: readonly Texture[], layers?: readonly number[]) => {
  const at = new Map(pictures.map((texture, layer) => [texture.source, layers?.[layer] ?? layer]));
  return (texture: Texture) => at.get(texture.source)!;
};

/** The parts' pictures in arrays of the mesh's own; the swatches stay in the model's. */
async function ownArrays(THREE: Three, parts: readonly Mesh[]): Promise<Arrays> {
  const masks = picturesOf(parts, MASKS), normals = picturesOf(parts, ['cBaseNormal']), real = masks.find(texture => !single(texture))!, uniforms = uniformsOf(parts[0]);
  return {
    own: {
      cMasks: { value: await layersOf(THREE, masks, sizeOf(real), real) }, cBaseNormals: { value: await layersOf(THREE, normals, sizeOf(normals[0]), normals[0]) },
      cGradients: uniforms['cGradients'], cNormals: uniforms['cNormals'],
    },
    mask: layerIn(masks), normal: layerIn(normals),
  };
}

/** Gives places back. Made apart, as the material is: it lives as long, and would keep the parts and their pictures. */
const releasing = (placed: readonly Placed[]) => () => { for (const one of placed) one.release(); };

/** The parts' pictures and swatches in the scene's arrays; null when one of them has no room, or a swatch's pixels are gone. */
async function sceneArrays(parts: readonly Mesh[], scene: SharedPictures): Promise<Arrays | null> {
  const masks = picturesOf(parts, MASKS), normals = picturesOf(parts, ['cBaseNormal']), real = masks.find(texture => !single(texture))!, placed: Placed[] = [];
  const release = releasing(placed);
  const place = async (...asked: Parameters<SharedPictures['place']>) => {
    const got = await scene.place(...asked);
    if (got) placed.push(got);
    return got;
  };
  const pictures = (kind: string, textures: readonly Texture[], like: Texture) => {
    const pixels = reader(sizeOf(like));
    return place(kind, sizeOf(like), like, textures.map(texture => () => pixels(texture)));
  };
  /** The swatches these parts' zones ask for, out of the model's array. */
  const swatches = async (name: 'cGradients' | 'cNormals', axis: 0 | 1) => {
    const array = picture(parts[0], name), { width, height, data } = array.image as Picture & { data: Uint8Array | null }, bytes = width * height * 4;
    if (!data) return null;
    const asked = [...new Set(parts.flatMap(part => (uniformsOf(part)['cLayers'].value as Vector[]).map(vector => vector.toArray()[axis])))];
    const got = await place(name, { width, height }, array, asked.map(layer => () => data.subarray(layer * bytes, (layer + 1) * bytes)));
    return got && { uniform: got.uniform, layer: (was: number) => got.layers[asked.indexOf(was)] };
  };
  const mask = await pictures('cMasks', masks, real), normal = mask && await pictures('cBaseNormals', normals, normals[0]);
  const gradients = normal && await swatches('cGradients', 0), bumps = gradients && await swatches('cNormals', 1);
  if (!bumps) {
    release();
    return null;
  }
  return {
    own: {}, shared: { cMasks: mask.uniform, cBaseNormals: normal.uniform, cGradients: gradients.uniform, cNormals: bumps.uniform }, release,
    mask: layerIn(masks, mask.layers), normal: layerIn(normals, normal.layers), gradient: gradients.layer, bump: bumps.layer,
  };
}

/** One mesh in the place of parts of one group. */
async function together(THREE: Three, parts: readonly Mesh[], scene: SharedPictures | null): Promise<Mesh> {
  const [first] = parts, material = first.material as Standard, own = uniformsOf(first);
  const arrays = (scene && await sceneArrays(parts, scene)) ?? await ownArrays(THREE, parts);
  const rows = new Float32Array(ROW * 4 * parts.length);
  parts.forEach((part, at) => {
    const row = rowOf(uniformsOf(part), [...MASKS.map(name => arrays.mask(picture(part, name))), arrays.normal(picture(part, 'cBaseNormal'))]);
    // A zone's first texel says which layers its swatches are
    for (let to = 0; to < ZONES * PER_ZONE.length * 4; to += PER_ZONE.length * 4) {
      row[to] = arrays.gradient?.(row[to]) ?? row[to];
      row[to + 1] = arrays.bump?.(row[to + 1]) ?? row[to + 1];
    }
    rows.set(row, at * ROW * 4);
  });
  const numbers = new THREE.DataTexture(rows, ROW, parts.length, THREE.RGBAFormat, THREE.FloatType);
  numbers.needsUpdate = true;

  const uniforms: Uniforms = {
    ...arrays.own, cNumbers: { value: numbers },
    cFrames: own['cFrames'], cForge: own['cForge'], cClip: own['cClip'], cForgeSlot: own['cForgeSlot'], cForgeScratch: own['cForgeScratch'],
  };
  const look = partsMaterial(THREE, material, uniforms, arrays.shared);
  const { release } = arrays;
  if (release) look.addEventListener('dispose', release);
  look.userData['coatedParts'] = parts.length;

  const geometry = joinedCorners(THREE, parts.map(part => part.geometry));
  const skinned = first as SkinnedMesh;
  let mesh: Mesh;
  if (skinned.isSkinnedMesh) {
    const bound = new THREE.SkinnedMesh(geometry, look);
    bound.bind(skinned.skeleton, skinned.bindMatrix);
    mesh = bound;
  } else {
    mesh = new THREE.Mesh(geometry, look);
  }
  mesh.name = first.name;
  mesh.frustumCulled = first.frustumCulled;
  mesh.visible = first.visible;
  mesh.layers.mask = first.layers.mask;
  first.matrix.decompose(mesh.position, mesh.quaternion, mesh.scale);
  return mesh;
}

/**
 * Joins the coated parts under `root` that can be, in a few meshes in their place. How many parts were joined. To be called
 * once the coatings are on and the pictures at their size, before anything else is joined to the materials' shaders. A
 * weapon's parts are joined by the same rule: they share its node. `gone` stops it between two meshes. With the `scene`'s
 * pictures the arrays are the whole scene's, and a part alone of its size goes in them too.
 */
export async function joinCoatedParts(THREE: Three, root: Object3D, gone: () => boolean = () => false, scene: SharedPictures | null = null): Promise<number> {
  // The shader must be the one this knows, or every part keeps its own
  if (!partsFragment(patchCoatingShader('#include <common>\n#include <map_fragment>'))) return 0;
  const groups = new Map<string, Mesh[]>();
  root.updateMatrixWorld(true);
  root.traverse(part => {
    const group = coatedPart(part) ? groupOf(part) : null;
    if (group) groups.set(group, [...(groups.get(group) ?? []), part as Mesh]);
  });
  const used: Texture[] = [];
  let joined = 0;
  for (const parts of groups.values()) {
    if (parts.length < (scene ? 1 : 2) || gone()) continue;
    const mesh = await together(THREE, parts, scene);
    parts[0].parent!.add(mesh);
    for (const part of parts) {
      part.removeFromParent();
      part.geometry.dispose();
      used.push(...[...MASKS, 'cBaseNormal'].map(name => picture(part, name)));
      (part.material as Standard).dispose();
    }
    joined += parts.length;
  }
  letGo(THREE, root, used);
  return joined;
}

/** Pictures whose pixels are in an array now: their decoded copies go, and the card's, where nothing left under `root` shows them (parts share some). */
function letGo(THREE: Three, root: Object3D, used: readonly Texture[]): void {
  const kept = new Set<unknown>();
  root.traverse(part => {
    for (const material of [(part as Mesh).material ?? []].flat())
      for (const value of [...Object.values(material), ...Object.values((material as unknown as { uniforms?: Uniforms }).uniforms ?? {}).map(uniform => uniform.value)])
        if (value instanceof THREE.Texture) kept.add(value.source);
  });
  for (const texture of new Set(used)) {
    if (kept.has(texture.source)) continue;
    (texture.image as { close?: () => void } | null)?.close?.();
    texture.dispose();
  }
}
