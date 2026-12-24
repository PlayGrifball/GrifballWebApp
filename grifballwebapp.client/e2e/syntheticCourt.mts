// A made-up court for the test of the replay theater's shaders (courtShaders.spec.ts): a GLB written in code, a few
// boards standing round a floor, one for each kind of material the court's look handles, and in the scene's extras
// everything that switches a part of the look on. No game file is in it and no number is copied from one: every size,
// color, strength and picture below was picked for this test, round numbers where any would do.
import { crc32, deflateSync } from 'node:zlib';

type Triple = [number, number, number];
type Rgba = [number, number, number, number];
type Json = Record<string, unknown>;

/**
 * The court's pieces, by kind, with how many cells each one's grid has: a prime of its own, so a draw of 6 x that many
 * indices is a draw of that piece and of nothing else in the scene (indicesOf).
 */
export const PIECES = {
  plain: 7, textured: 11, forgeBlock: 13, glass: 17, rock: 19, water: 23, emissive: 29, cutOut: 31, hardLight: 37, lightBeam: 41,
  scoreLit: 43, scoreDark: 47, farRing: 53, farTree: 59, bed: 61,
  blockPicture: 67, blockGlow: 71, blockDark: 73, blockRed: 79,
} as const;
export type Piece = keyof typeof PIECES;
/** How many indices a piece is drawn with. */
export const indicesOf = (piece: Piece): number => 6 * PIECES[piece];

/** A PNG picture, `size` pixels a side unless its height is given, each pixel's color from its place. */
function png(size: number, pixel: (x: number, y: number) => Rgba, height = size): Buffer {
  const chunk = (type: string, data: Buffer): Buffer => {
    const body = Buffer.concat([Buffer.from(type, 'latin1'), data]);
    const length = Buffer.alloc(4), sum = Buffer.alloc(4);
    length.writeUInt32BE(data.length);
    sum.writeUInt32BE(crc32(body));
    return Buffer.concat([length, body, sum]);
  };
  const header = Buffer.alloc(13);
  header.writeUInt32BE(size, 0);
  header.writeUInt32BE(height, 4);
  // 8 bits a channel, RGBA
  header.set([8, 6, 0, 0, 0], 8);
  // Each row: a filter byte (none), then its pixels
  const rows = Buffer.concat(Array.from({ length: height }, (_, y) => Buffer.from([0, ...Array.from({ length: size }, (__, x) => pixel(x, y)).flat()])));
  return Buffer.concat([Buffer.from([0x89, 0x50, 0x4e, 0x47, 0x0d, 0x0a, 0x1a, 0x0a]), chunk('IHDR', header), chunk('IDAT', deflateSync(rows)), chunk('IEND', Buffer.alloc(0))]);
}

/** The court's few pictures, all 8 x 8: any slot of the look that wants a picture takes the one of these that suits it. */
const bump = (x: number, y: number): Rgba => [128 + 20 * (x % 2), 128 + 20 * (y % 2), 250, 255];
const smooth = (x: number, y: number): Rgba => [100 + 12 * x, 100 + 12 * y, 160, 255];
const pictures = {
  checks: png(8, (x, y) => ((x + y) % 2 ? [220, 180, 140, 255] : [90, 120, 160, 255])),
  // A normal map: nearly flat, leaning one way and the other
  bumps: png(8, bump),
  // Smooth, every channel at a middling value
  noise: png(8, smooth),
  // A coating's own: it lets go of them once they are in its arrays, so nothing else may show them
  swatch: png(8, smooth), swatchBumps: png(8, bump),
  // A batch's own: they are copied into its arrays, which one the graphics card has already is not
  block: png(8, (x, y) => ((x + y) % 2 ? [200, 200, 220, 255] : [60, 90, 120, 255])), blockLight: png(8, smooth),
  // A cut-out's holes
  holes: png(8, (x, y) => [80, 160, 80, (x >> 1) % 2 === (y >> 1) % 2 ? 255 : 0]),
};
type Picture = keyof typeof pictures;
const pictureNames = Object.keys(pictures) as Picture[];
const picture = (name: Picture) => pictureNames.indexOf(name);
const uri = (data: Buffer): string => `data:image/png;base64,${data.toString('base64')}`;
const checks = uri(pictures.checks), bumps = uri(pictures.bumps), noise = uri(pictures.noise);

/** The material extensions the render service writes (infiniteCoating.ts, gameRocks.ts, hardLight.ts), with this court's own numbers. */
const zone = (color: Triple): Json => ({
  on: true, gradient: picture('swatch'), normal: picture('swatchBumps'), gradientScale: [2, 2], normalScale: [2, 2],
  top: color, mid: color.map(c => c / 2), bot: color.map(c => c / 4), roughness: 2, roughnessBlack: 0.5, roughnessWhite: 1, metallic: 0.5,
  scratchColor: [0.5, 0.5, 0.5], scratchMetallic: 0.5, scratchRoughness: 0.5, emissive: 0,
});
const coating: Json = {
  texCoord: 1, swatchTexCoord: 0, textures: { asg: picture('noise'), mask0: picture('checks'), normal: picture('bumps') },
  density: [1, 1], offset: [0, 0], grime: 0.5, scratch: 0.5, ao: 1, detailNormals: true,
  zones: [zone([0.8, 0.5, 0.2]), zone([0.2, 0.5, 0.8]), zone([0.5, 0.8, 0.2]), zone([0.6, 0.6, 0.6]), null, null, null, zone([0.3, 0.2, 0.1])],
};
const rock: Json = {
  strength: 1,
  layers: [false, true, false].map((second, i) => ({
    second, scale: [2 + i, 2 + i], offset: [0, 0], bumpsScale: [3, 3], bumpsOffset: [0, 0], colors: [[0.2, 0.2, 0.2], [0.4, 0.4, 0.3], [0.6, 0.6, 0.5]], rough: [0.5, 0.5], strength: 0.5,
  })),
  textures: { weights: picture('checks'), control0: picture('noise'), bumps0: picture('bumps'), control1: picture('noise'), bumps1: picture('bumps'), control2: picture('noise'), bumps2: picture('bumps') },
};
/** A field left out is 0. */
const hardLight: Json = {
  shader: 'hardLight', texCoord: 0, texCoord1: 1, scaleTexCoord: 2,
  values: {
    Edge_Lerp_Mult: [1], Density_Mult: [1], Pattern_Tex_Mult: [0.5], Pattern_transform: [1, 1, 0, 0], Pattern_Tile: [2, 2], Color_Emissive: [0.2, 0.5, 1], Emissive_Mult: [2],
    Circuits_Tex_Mult: [0.5], Circuits_Tile: [2, 2], Circuits_transform: [1, 1, 0, 0], Density_Add: [0.3], Energy_transform: [1, 1, 0, 0], Energy_1_Tile: [1, 1], Energy_2_Tile: [2, 2],
    Energy_1_Scroll: [0.1, 0], Energy_2_Scroll: [0, 0.1], Energy_Mult: [0.5], UVD_transform: [1, 1, 0, 0], UVD_Tile: [1, 1], Reveal_TValue: [1], Pulse_Pow: [2], Pulse_Mult: [1], Pulse_Tile_Mult: [1],
    LongEdge_Steepness: [4], ShortEdge_Steepness: [4], Color_Pulse: [1, 1, 1], Reveal_Edge_Pow: [1], EdgeNoise_transform: [1, 1, 0, 0], EdgeNoise_Tile: [1, 1], EdgeNoise_Pow: [1], EdgeNoise_Mult: [1],
    Border_transform: [1, 1, 0, 0], Border_Tex_Pow: [1], Border_Tex_Mult: [1], Global_Opacity: [1],
  },
  textures: { pattern: picture('checks'), circuits: picture('checks'), energy: picture('noise'), uvd: picture('noise'), edgeNoise: picture('noise'), border: picture('checks') },
};
const lightBeam: Json = {
  shader: 'lightBeam', texCoord: 0, texCoord1: 1, scaleTexCoord: 2,
  values: {
    diffuse_texture1_transform: [1, 1, 0, 0], diffuse_texture1_tint: [0.2, 0.5, 1], diffuse_texture1_intensity: [1], diffuse_texture2_transform: [1, 1, 0, 0], diffuse_texture2_tint: [1, 1, 1],
    diffuse_texture2_intensity: [1], mask_texture_transform: [1, 1, 0, 0], alpha_map_transform: [1, 1, 0, 0], use_alpha_map_red: [1], alpha_multiplier: [1], fresnel_intensity: [1], fresnel_power: [1],
    map_scale_u: [1], map_scale_v: [1], map_slide_u: [0.1], uv_distortion_map_transform: [1, 1, 0, 0], basemap_uv_distortion_strength: [0.1], time_multiplier: [1],
  },
  textures: { diffuse1: picture('checks'), diffuse2: picture('noise'), mask: picture('noise'), alpha: picture('noise'), uvd: picture('noise') },
};

const map = (name: Picture) => ({ index: picture(name) });
/** A material's roughness and metal beside its color or picture. */
const rough = (pbr: Json): Json => ({ roughnessFactor: 0.6, metallicFactor: 0.2, ...pbr });
/** The baked pictures a rock and a Forge block carry for whoever does not draw their layers. */
const baked: Json = { pbrMetallicRoughness: rough({ baseColorTexture: map('checks'), metallicRoughnessTexture: map('noise') }), normalTexture: map('bumps'), occlusionTexture: map('noise') };
/** Each piece's material, by the piece's name. */
const materials: Record<Piece, Json> = {
  plain: { pbrMetallicRoughness: rough({ baseColorFactor: [0.5, 0.45, 0.4, 1] }) },
  textured: baked,
  forgeBlock: { ...baked, extensions: { PLAYGRIFBALL_infinite_coating: coating } },
  glass: { pbrMetallicRoughness: rough({ baseColorFactor: [0.6, 0.8, 1, 0.4] }), alphaMode: 'BLEND' },
  rock: { ...baked, extensions: { PLAYGRIFBALL_rock: rock } },
  water: { pbrMetallicRoughness: rough({ baseColorTexture: map('noise') }), normalTexture: map('bumps') },
  // With a picture, so that its program is its own: its uniforms are then this piece's
  emissive: { pbrMetallicRoughness: rough({ baseColorFactor: [0.1, 0.1, 0.1, 1] }), emissiveFactor: [1, 0.5, 0.1], emissiveTexture: map('checks'), extensions: { KHR_materials_emissive_strength: { emissiveStrength: 6 } } },
  cutOut: { pbrMetallicRoughness: rough({ baseColorTexture: map('holes') }), alphaMode: 'MASK', doubleSided: true },
  hardLight: { pbrMetallicRoughness: rough({ baseColorFactor: [0.2, 0.5, 1, 0.5] }), alphaMode: 'BLEND', extensions: { PLAYGRIFBALL_hard_light: hardLight } },
  lightBeam: { pbrMetallicRoughness: rough({ baseColorFactor: [0.2, 0.5, 1, 0.5] }), alphaMode: 'BLEND', extensions: { PLAYGRIFBALL_hard_light: lightBeam } },
  scoreLit: { pbrMetallicRoughness: rough({ baseColorFactor: [0, 0, 0, 1] }), emissiveFactor: [1, 0, 0] },
  scoreDark: { pbrMetallicRoughness: rough({ baseColorFactor: [0, 0, 0, 1] }), emissiveFactor: [0, 1, 0] },
  farRing: { pbrMetallicRoughness: rough({ baseColorFactor: [0.4, 0.5, 0.6, 1] }) },
  farTree: { pbrMetallicRoughness: rough({ baseColorFactor: [0.2, 0.4, 0.2, 1] }) },
  bed: { pbrMetallicRoughness: rough({ baseColorFactor: [0.7, 0.6, 0.4, 1] }) },
  // Four that differ in their numbers and pictures alone: a batch (gameBatches.ts)
  blockPicture: { pbrMetallicRoughness: rough({ baseColorTexture: map('block') }) },
  blockGlow: { pbrMetallicRoughness: rough({ baseColorTexture: map('block') }), emissiveFactor: [0.2, 0.2, 0.2], emissiveTexture: map('blockLight') },
  blockDark: { pbrMetallicRoughness: rough({ baseColorFactor: [0.1, 0.1, 0.1, 1] }) },
  blockRed: { pbrMetallicRoughness: rough({ baseColorFactor: [0.6, 0.1, 0.1, 1] }) },
};

/** Where a piece is: its middle (meters, over the floor), its two sides, and whether it lies face up or stands facing the camera. */
interface Place { at: Triple, size: [number, number], lying?: boolean, name?: string }
/** The pieces whose corners are kept in small numbers, as the render service keeps every piece's (KHR_mesh_quantization): their shape is one unit wide, and scaled where it stands. */
const small: readonly Piece[] = ['blockPicture', 'blockGlow', 'blockDark', 'blockRed'];
/**
 * The boards stand in a row beyond the players' half of the floor, seen from the theater's first camera (in front of the
 * court and above it), the water behind them. The two trees are one shape far off: the scene draws such a set in one go.
 */
const places: Record<Piece, Place[]> = {
  plain: [{ at: [0, 0, 0], size: [90, 64], lying: true }],
  forgeBlock: [{ at: [0, 0.2, 0], size: [16, 12], lying: true }],
  textured: [{ at: [-34, 3, -34], size: [7, 6] }],
  glass: [{ at: [-26, 3, -34], size: [7, 6] }],
  rock: [{ at: [-18, 3, -34], size: [7, 6] }],
  emissive: [{ at: [-10, 3, -34], size: [7, 6] }],
  scoreLit: [{ at: [-4, 3, -34], size: [3, 6], name: 'Digit @1' }],
  scoreDark: [{ at: [0, 3, -34], size: [3, 6], name: 'Digit @2' }],
  cutOut: [{ at: [6, 3, -34], size: [7, 6] }],
  hardLight: [{ at: [14, 3, -34], size: [7, 6] }],
  lightBeam: [{ at: [22, 3, -34], size: [7, 6] }],
  water: [{ at: [0, -0.5, -48], size: [90, 24], lying: true }],
  bed: [{ at: [0, -3, -48], size: [90, 24], lying: true }],
  farRing: [{ at: [0, 0, -2000], size: [900, 900] }],
  blockPicture: [{ at: [-28, 2, -20], size: [4, 4] }],
  blockGlow: [{ at: [-20, 2, -20], size: [4, 4] }],
  blockDark: [{ at: [20, 2, -20], size: [4, 4] }],
  blockRed: [{ at: [28, 2, -20], size: [4, 4] }],
  farTree: [{ at: [-30, -20, -170], size: [20, 60] }, { at: [30, -20, -170], size: [20, 60] }],
};

/** A board of `cells` cells in a row about its own middle, with three sets of texture coordinates. */
function board(cells: number, [width, height]: [number, number], lying: boolean) {
  const position: number[] = [], normal: number[] = [], uv: number[] = [], scale: number[] = [], index: number[] = [];
  for (let i = 0; i <= cells; i++) {
    for (const v of [0, 1]) {
      const across = (i / cells - 0.5) * width, up = (0.5 - v) * height;
      position.push(...(lying ? [across, 0, -up] : [across, up, 0]));
      normal.push(...(lying ? [0, 1, 0] : [0, 0, 1]));
      uv.push(i / cells, v);
      scale.push(1, 1);
    }
    if (i < cells) index.push(2 * i, 2 * i + 1, 2 * i + 2, 2 * i + 2, 2 * i + 1, 2 * i + 3);
  }
  return { position, normal, uv, scale, index };
}

/** The bytes of a GLB: its JSON and the one buffer behind it. */
function glb(json: Json, buffer: Buffer): Buffer {
  const text = Buffer.from(JSON.stringify(json));
  const padded = Buffer.concat([text, Buffer.alloc((4 - (text.length % 4)) % 4, ' ')]);
  const words = (...values: number[]) => Buffer.from(new Uint32Array(values).buffer);
  return Buffer.concat([
    words(0x46546c67, 2, 12 + 8 + padded.length + 8 + buffer.length), words(padded.length, 0x4e4f534a), padded, words(buffer.length, 0x004e4942), buffer,
  ]);
}

/** Collects what a GLB's buffer holds, and says where. */
class Bytes {
  readonly bufferViews: Json[] = [];
  readonly accessors: Json[] = [];
  private readonly parts: Buffer[] = [];
  private length = 0;

  view(data: Buffer): number {
    const padding = Buffer.alloc((4 - (data.length % 4)) % 4);
    this.bufferViews.push({ buffer: 0, byteOffset: this.length, byteLength: data.length });
    this.parts.push(data, padding);
    this.length += data.length + padding.length;
    return this.bufferViews.length - 1;
  }

  floats(values: number[], components: 2 | 3): number {
    const of = (pick: (...n: number[]) => number) => Array.from({ length: components }, (_, c) => pick(...values.filter((__, i) => i % components === c)));
    this.accessors.push({
      bufferView: this.view(Buffer.from(new Float32Array(values).buffer)), componentType: 5126, count: values.length / components, type: `VEC${components}`, min: of(Math.min), max: of(Math.max),
    });
    return this.accessors.length - 1;
  }

  /** Numbers of -1 to 1 (places, turns) or 0 to 1 (places on a picture) in 16 or 8 bits, each corner's in a row of whole words. */
  small(values: number[], components: 2 | 3, kind: 'place' | 'turn' | 'picture'): number {
    const [type, componentType, most, bytes] = { place: [Int16Array, 5122, 32767, 2], turn: [Int8Array, 5120, 127, 1], picture: [Uint16Array, 5123, 65535, 2] }[kind] as [typeof Int16Array, number, number, number];
    const wide = components === 3 ? 4 : 2, count = values.length / components, row = new type(count * wide);
    values.forEach((value, i) => { row[Math.floor(i / components) * wide + (i % components)] = Math.round(value * most); });
    const bufferView = this.view(Buffer.from(row.buffer)), of = (pick: (...n: number[]) => number) => Array.from({ length: components }, (_, c) => pick(...[...row].filter((__, i) => i % wide === c)));
    if (wide > components) this.bufferViews[bufferView]['byteStride'] = wide * bytes;
    this.accessors.push({ bufferView, componentType, normalized: true, count, type: `VEC${components}`, min: of(Math.min), max: of(Math.max) });
    return this.accessors.length - 1;
  }

  indices(values: number[]): number {
    this.accessors.push({ bufferView: this.view(Buffer.from(new Uint16Array(values).buffer)), componentType: 5123, count: values.length, type: 'SCALAR' });
    return this.accessors.length - 1;
  }

  all(): Buffer {
    return Buffer.concat(this.parts);
  }
}

/** The file of a court whose floor is at `floor` meters, as the render service lays one out: everything, or `environment` left out. */
export function syntheticCourt(floor: number): Buffer {
  const bytes = new Bytes();
  const images = pictureNames.map(name => ({ bufferView: bytes.view(pictures[name]), mimeType: 'image/png' }));
  const pieces = Object.keys(PIECES) as Piece[];
  const meshes: Json[] = [], nodes: Json[] = [];
  pieces.forEach((piece, material) => {
    const { size, lying } = places[piece][0], isSmall = small.includes(piece);
    const made = board(PIECES[piece], isSmall ? [1, 1] : size, lying ?? false);
    const uv = isSmall ? bytes.small(made.uv, 2, 'picture') : bytes.floats(made.uv, 2);
    const attributes = isSmall ? { POSITION: bytes.small(made.position, 3, 'place'), NORMAL: bytes.small(made.normal, 3, 'turn'), TEXCOORD_0: uv } : { POSITION: bytes.floats(made.position, 3), NORMAL: bytes.floats(made.normal, 3), TEXCOORD_0: uv, TEXCOORD_1: uv, TEXCOORD_2: bytes.floats(made.scale, 2) };
    meshes.push({ name: piece, primitives: [{ attributes, indices: bytes.indices(made.index), material }] });
    places[piece].forEach(({ at, name }, i) => nodes.push({ name: name ?? `${piece}-${i}`, mesh: material, translation: [at[0], at[1] + floor, at[2]], ...(isSmall ? { scale: [size[0], size[1], 1] } : {}) }));
  });
  const buffer = bytes.all();
  return glb({
    asset: { version: '2.0', generator: 'e2e/syntheticCourt.mts' },
    extensionsUsed: ['PLAYGRIFBALL_infinite_coating', 'PLAYGRIFBALL_rock', 'PLAYGRIFBALL_hard_light', 'KHR_materials_emissive_strength', 'KHR_mesh_quantization'],
    extensionsRequired: ['KHR_mesh_quantization'],
    scene: 0, scenes: [{ nodes: nodes.map((_, i) => i), extras: { environment: environment(floor) } }],
    nodes, meshes, materials: pieces.map(name => ({ name, ...materials[name] })),
    textures: images.map((_, source) => ({ source, sampler: 0 })), samplers: [{ magFilter: 9729, minFilter: 9987, wrapS: 10497, wrapT: 10497 }], images,
    accessors: bytes.accessors, bufferViews: bytes.bufferViews, buffers: [{ byteLength: buffer.length }],
  }, buffer);
}

/** A file with one small box named `ball` in it, for the game's ball model; it has no clips, so it answers for those too. */
export function syntheticBall(): Buffer {
  const bytes = new Bytes();
  const made = board(1, [1, 1], false);
  const attributes = { POSITION: bytes.floats(made.position, 3), NORMAL: bytes.floats(made.normal, 3) };
  const mesh = { primitives: [{ attributes, indices: bytes.indices(made.index) }] };
  const buffer = bytes.all();
  return glb({
    asset: { version: '2.0' }, scene: 0, scenes: [{ nodes: [0] }], nodes: [{ name: 'ball', mesh: 0 }], meshes: [mesh],
    accessors: bytes.accessors, bufferViews: bytes.bufferViews, buffers: [{ byteLength: buffer.length }],
  }, buffer);
}

/** The cells of a made-up Spartan's parts, by the player's number: primes' neighbors far above the court's own, each player's their own. */
const spartanCells = { body: 1001, hammer: 1101, sword: 1201 } as const;
/** How many indices a player's Spartan's part is drawn with. */
export const spartanIndices = (part: keyof typeof spartanCells, player: number): number => 6 * (spartanCells[part] + player);

/** A player's light Spartan, as the render service lays one out: a body, and under the hand a hammer and a sword, each a marked node at no size until it is held. */
export function syntheticSpartan(player: number): Buffer {
  const bytes = new Bytes();
  const parts = Object.keys(spartanCells) as (keyof typeof spartanCells)[];
  const meshes = parts.map(part => {
    const made = board(spartanCells[part] + player, part === 'body' ? [0.6, 1.8] : [1, 0.2], false);
    return { name: part, primitives: [{ attributes: { POSITION: bytes.floats(made.position, 3), NORMAL: bytes.floats(made.normal, 3) }, indices: bytes.indices(made.index) }] };
  });
  const held = (weapon: string, mesh: number) => ({ name: `weapon:${weapon}`, extras: { weapon }, scale: [0, 0, 0], mesh });
  const buffer = bytes.all();
  return glb({
    asset: { version: '2.0' }, scene: 0, scenes: [{ nodes: [0, 1] }], meshes,
    nodes: [{ name: 'body', mesh: 0, translation: [0, 0.9, 0] }, { name: 'b_r_grip', translation: [0.4, 1, 0], children: [2, 3] }, held('Gravity Hammer', 1), held('Energy Sword', 2)],
    accessors: bytes.accessors, bufferViews: bytes.bufferViews, buffers: [{ byteLength: buffer.length }],
  }, buffer);
}

/** A property of an effect that stays at one value (gameBeams.ts's GameFunction). */
const still = (value: number): Json => ({ min: value, max: value, of: 'age' });
/** The camera's fades of an effect: none within the court. */
const fades = { nearCutoff: 0, nearRange: 0.1, farRange: 400, farCutoff: 1000 };
const base64 = (values: number[]): string => Buffer.from(new Uint16Array(values).buffer).toString('base64');

/** What the stars and the nebula's materials both have. */
const starlight = {
  tint: [1, 1, 1], colorIntensity: 1, emissiveColor: [1, 1, 1], emissiveIntensity: 0.5, skyColorPosZ: [0.1, 0.1, 0.2], skyIntensity: 1,
  primarySunColor: [0.1, 0.1, 0.1], staticTint: [1, 1, 1], staticTintIntensity: 0.1,
};

/** The display's grade table that changes nothing: two texels a side, each its own place. */
function neutralGrade(): Json {
  const table = Array.from({ length: 8 }, (_, i) => [i & 1, (i >> 1) & 1, i >> 2].map(bit => bit * 65535)).flat();
  return { size: 2, lut: base64(table), encoding: 'uint16-le-rgb', paperWhite: 100, shoulder: [5, 20] };
}

/** The global cubemap's picture: six faces side by side, and under them each one's power of two (here 2^0). */
function cubemap(): Json {
  const size = 4;
  const drawn = png(6 * size, (x, y) => (y < size ? [40 + 30 * Math.floor(x / size), 90, 140, 255] : [128, 128, 128, 255]), 2 * size);
  return { size, picture: uri(drawn), encoding: 'rgb / 255 * 2^(exponent - 128)', faces: ['+x', '-x', '+y', '-y', '+z', '-z'], tint: [1, 1, 1], skyVisibilityFactor: 1 };
}

const waterValues = {
  flow_blend_period: [1], waterLayer1_scrolling: [0.1, 0], waterLayer2_scrolling: [0, 0.1], waterLayer1_normal_texture_transform: [0.5, 0.5, 0, 0],
  waterLayer2_normal_texture_transform: [0.25, 0.25, 0, 0], water_normalIntensity: [1], water_normal_scrolling_speed: [1], specular_normal_intensity_multiplier: [1],
  normalWarpIntensity: [1], normalIntensityNear: [1], normalIntensityFar: [0.5], normalIntensityStart: [0], normalIntensityEnd: [100], packed_noise_texture_transform: [0.1, 0.1, 0, 0],
  packed_noise_speed: [0.1, 0.1], water_roughness: [0.1], surface_energy_loss: [0.1], vista_fade_distance: [100, 200], vista_fallback_color: [0.2, 0.3, 0.4], vistaWaterDepth: [1],
  water_fade_edge_reflection: [0.5], reflection_edge_fade_strength: [0.5], waterEdgeFadeNormal: [0.5], waterEdgeFadeSpec: [2], water_refraction_scale: [100],
  offscreen_refraction_correction_scale: [1], refraction_screen_edge_falloff: [2], refraction_center_falloff: [10], refraction_disocclude_distance: [10], surface_porosity: [0.2],
  caustics_texture_transform: [1, 1, 0, 0], caustics_color: [1, 1, 1], caustics_opacity: [0.5], caustics_speed: [0.1, 0.1], caustics_noise_offset_multiplier: [0.1], caustics_depth_falloff: [1],
  fog_color_top: [0.5, 0.7, 0.6], fog_color_btm: [0.1, 0.2, 0.3], fog_blend_scale: [1], fog_blend_bias: [0], fog_cloudiness: [0.5], fog_opacity: [0.5], fog_opacity_blend: [1],
  fog_top_down_modifier: [0], occlusion_opacity_mask: [1, 1], globalWaterDepth: [0.5],
};

/** The map's energy stream: a sheet of one cell, the shader's five pictures, every switch and strength at the shader's own default. */
const stream = {
  mesh: {
    vertices: 4, positions: base64([32768, 0, 0, 32768, 0, 65535, 32768, 65535, 0, 32768, 65535, 65535]), uvs: base64([0, 0, 65535, 0, 0, 65535, 65535, 65535]), indices: base64([0, 1, 2, 2, 1, 3, 0, 2, 1, 2, 3, 1]),
    bounds: { min: [-0.1, 0, -1], max: [0.1, 2, 1] }, uvBounds: { min: [0, 0], max: [1, 1] },
  },
  layers: [{
    color: 'primary', offset: [0, 0, -2], scaleX: 1, scaleY: 1, intensity: still(2), alpha: 1, alpha2: still(1), pictures: [1, 2, 1, 3, 1], scroll: [{ picture: 1, v: 0.5 }],
    material: { transforms: Array.from({ length: 5 }, () => [1, 1, 0, 0]), constants: { distortTex01: true, distortionXStrength: 0.1, yDistortionPower: 0.1 } },
  }],
  fades: { nearCutoff: 0, nearRange: 0, farRange: 500, farCutoff: 1000 }, cameraRange: [0, 100], lodDropDistance: 1000,
};

/** What the court's file says of its level and its map (scene.extras.environment): every part the theater's look reads. */
function environment(floor: number): Json {
  const at = (x: number, y: number, z: number): Triple => [x, y + floor, z];
  return {
    // The plain light and sky, which a phone keeps
    sky: { zenith: [0.1, 0.3, 0.7], horizon: [0.6, 0.7, 0.8] }, sun: { direction: [0.4, 0.7, 0.5], color: [1, 0.9, 0.8], intensity: 2 }, ambient: [0.3, 0.3, 0.3],
    dws: {
      sun: { azimuth: 30, latitudeModifier: 20, timeOfDayAngle: 40, seasonModifier: 0, intensity: 3, color: [1, 0.9, 0.8] },
      sky: { skyTint: [1, 1, 1], intensity: 2, colorPositiveZ: [0.3, 0.4, 0.6], colorPositiveX: [0.3, 0.3, 0.4], colorNegativeX: [0.2, 0.2, 0.3], colorPositiveY: [0.3, 0.3, 0.3], colorNegativeY: [0.2, 0.2, 0.2] },
      atmosphere: { rayleighScale: 20, mieScale: 100, mieMultipliedTintStrength: 0.5 },
    },
    mapLighting: { atmosphericFog: { offset: 0.1, nearFalloff: 500, intensity: 0.5, depthScale: 1, falloffUp: 0.5, falloffDown: 0.5, skyFogIntensity: 1, inscattering: 0.5 } },
    display: neutralGrade(),
    stars: {
      ...starlight, tiling: [2, 2], emissiveTiling: [2, 2], pictures: { color: noise, twinkle: checks },
      dome: { split: 0.1, upper: { center: [0.5, 0.5], matrix: [[0.5, 0], [0, 0.5]] }, lower: { center: [0.5, 0.5], matrix: [[0.5, 0], [0, 0.5]] } },
    },
    nebula: {
      ...starlight, nebulaIntensity: 0.5, picture: noise,
      band: { center: [0.1, 0, 0], axis: [0, 0, 1], zero: [1, 0, 0], side: [0, 1, 0], uOffset: 0, rings: [[-60, 1], [0, 1.1], [60, 1]] },
    },
    globalCubemap: cubemap(),
    reflectionVolumes: [{ position: at(0, 2, 0), min: at(-50, -2, -40), max: at(50, 8, 40) }],
    cloudShadows: {
      minimumStrength: 0.2, gradient: 2, maximumStrength: 0.9, contrastFactor: 1.5, contrastThreshold: 0.5, opacity: 1, scalar: 0.5, tilt: 0.1, pictures: { clouds: noise },
      cascades: [{ rangeStart: 0, rangeEnd: 30, scale: 20, offsetX: 0.25, offsetY: 0.5, picture: 'clouds' }, { rangeStart: 20, rangeEnd: 1000, scale: 50, offsetX: 1.5, offsetY: 0, picture: 'clouds' }],
    },
    lights: [
      { type: 0, position: at(-10, 4, -5), color: [1, 0.6, 0.3], brightness: 5, nearAttenuation: 0.5, range: 6, minimumRoughness: 0.2 },
      { type: 1, position: at(10, 6, -5), direction: [0, -1, 0], color: [0.3, 0.6, 1], brightness: 5, innerCone: 30, outerCone: 60, nearAttenuation: 0.5, range: 6 },
    ],
    water: {
      unitMeters: 3.048, curves: { normal1: 'linear', normal2: 'linear', noise: 'srgb', caustics: 'linear' },
      surfaces: [{ material: 'water', values: waterValues, pictures: { normal1: bumps, normal2: bumps, noise, caustics: checks } }],
    },
    // The board shows its first segment at 0 and its second at 1
    scoreboard: { teams: [{ team: 0, segments: [1, 2], scores: { 0: [1], 1: [2] } }] },
    // A tower's beam: its column of streaks, its ball and a glow that rides it, in one play far longer than the test
    beacons: [{ position: at(32, 0, -30), up: [0, 1, 0] }],
    beam: {
      unitMeters: 3.048, rise: 20, loop: { main: 1000, delay: 1 }, colors: { main: [1, 0.8, 0.4] },
      pictures: { streak: noise, distortion: bumps, spark: noise }, curves: { streak: 'srgb', distortion: 'linear', spark: 'srgb' },
      systems: [
        { name: 'column', space: 'world', emitters: [{ color: 'main', rate: still(0.5), count: 4 }], path: [0, 20], lifespan: still(1000), size: still(1), fades, fog: true, intensity: still(2), alpha: still(1),
          pixel: { distortionScale: [1, 1], distortionSlide: [0, 0.1], distortionStrength: 0.1 } },
        { name: 'ball', space: 'local', emitters: [{ color: 'main', count: 1 }], path: [0, 20], lifespan: still(1000), size: still(5), fades, model: 'sphere', intensity: still(2), alpha: still(1),
          pixel: { base: 'spark', alpha: 'streak', distortion: 'distortion', fresnel: [1, 1], scrollV: 'alpha' } },
        { name: 'glow', space: 'local', emitters: [{ color: 'main', count: 1 }], path: [0, 20], lifespan: still(1000), size: still(1), billboard: 'camera', fades, fog: true, intensity: still(2), alpha: still(1), pixel: { base: 'spark' } },
        { name: 'halo', space: 'local', emitters: [{ color: 'main', count: 1 }], path: [0, 20], lifespan: still(1000), size: still(1), billboard: 'marker', fades, intensity: still(2), alpha: still(1), pixel: { base: 'spark', red: true } },
      ],
    },
    // The waterfall's steam and its streaks
    effects: {
      unitMeters: 3.048, gravity: 3, pictures: { steam: { uri: noise, columns: 2, rows: 2 } },
      systems: {
        steam: {
          color: 'primary', emitters: [{ shape: 'plane', axis: [0, 1, 1], angle: 20, rate: 2 }], lifespan: still(4), speed: still(1), gravity: 0, drag: still(0), size: still(1), intensity: 1, alpha: still(0.5),
          fades: { nearCutoff: 0, nearRange: 0, farRange: 500, farCutoff: 1000 }, lodDropDistance: 1000, picture: 'steam', frames: 4, frameIndex: 0, animationRate: 0.5, blend: 'alpha',
        },
      },
      modelPictures: { 1: noise, 2: checks, 3: bumps }, models: { energyStream: { ...stream, pictureCurves: { 1: 'srgb', 2: 'srgb', 3: 'linear' } } },
    },
    placedEffects: ['steam', 'energyStream'].map((effect, i) => ({ effect, position: at(28 + 6 * i, 1, -34), up: [1, 0, 0], forward: [0, 0, 1], fxScale: 1, primary: [1, 1, 1], secondary: [1, 1, 1] })),
  };
}
