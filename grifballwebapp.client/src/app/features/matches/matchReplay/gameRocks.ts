/**
 * A court's rocks as the game's rock shader draws them, per pixel.
 *
 * The render service bakes each rock whole into the file's plain pictures (colors, occlusion and roughness: what any
 * viewer and a phone show) and gives its material `PLAYGRIFBALL_rock`, read here. A baked picture has a texel every
 * meter or two of a cliff, while the game lays three layers over the rock that each repeat many times across it: the
 * grain a rock face shows comes from them. So a desktop lays the layers itself, as the game's pixel shader does (EXACT:
 * the service read it from the shader's bytecode; its README, "Rocks"):
 *
 * - each layer has a control picture (roughness in red, occlusion in green, and in blue where along the layer's
 *   bottom, middle and top colors the color is) and a normal picture (x and y as stored, y down the picture), repeated
 *   `scale` times from `offset` over the mesh's first texture coordinates or, for a layer that says `second`, over the
 *   ones the rock's own pictures are read through;
 * - the second layer is mixed with the first by the weights picture's red, and the third lies over both by its green
 *   (the service baked the game's mask and height blend into the two): its color is laid over theirs as a hard light
 *   (under a half it multiplies, over it screens: not a mix), its roughness and occlusion replace theirs, and their
 *   normal is turned the way the surface's normal turns onto the third's;
 * - the whole is then turned from the surface's normal onto the rock's own: the model's sculpted cracks and ledges,
 *   without the layers. The game's picture of them holds normals in the model's axes, which the object's matrix turns,
 *   scale and all (gameNormals.ts). A file made before its rocks carried that picture (`own`) has it baked alone, in the
 *   tangent frame of the rock's coordinates (the material's normal picture).
 *
 * OURS: the six repeating pictures are one array texture of four layers, whatever side each has (drawn at the largest's, at
 * most ROCK_SIDE), with mipmaps of its own: layer k holds the k-th control picture's three channels and, as its alpha, its
 * normal picture's x; the last holds the three normal pictures' y. That is two thirds of the memory of a layer for each, and as
 * many reads: a rock layer's two pictures repeat alike (every one's in Sigma Stadium). One whose do not reads its x once more. A browser on Windows or a Mac gives a fragment shader 16 textures (MAX_TEXTURE_IMAGE_UNITS),
 * of which the sun's shadow maps, the clouds, the occlusion and the reflections take nine and the rock's own normal one.
 *
 * The layers' occlusion is every light's (EXACT, shbc 948808172, 1980331037 and 975957751): the sun and the lamps lose it, and
 * the flatter a light comes in the more of the grain lies in its own shadow (gameAo.ts, gameAoLeft); the sky's light takes the
 * smaller of it and the screen's.
 *
 * A layer's bumps lie in the frame the game's shaders make (EXACT): the way u runs over the surface, straightened against
 * the normal and one long, and at a right angle to both; so a rock drawn out along one axis keeps the strength of its
 * bumps both ways. INFERRED: that way is worked out here from the screen-space change of the coordinates; the game
 * stores it for the first set, and an angle to turn it by for the second. Left out, as the service leaves it out: the blend with the level's terrain.
 */
import { AppLog } from '@core/telemetry/appLog';
import { GAME_NORMAL, OWN_NORMAL } from './gameNormals';
import { joinShader } from './shaderPatch';

type Three = typeof import('three');
type Object3D = InstanceType<Three['Object3D']>;
type Mesh = InstanceType<Three['Mesh']>;
type Material = InstanceType<Three['Material']>;
type Standard = InstanceType<Three['MeshStandardMaterial']>;
type Texture = InstanceType<Three['Texture']>;

export const ROCK_EXTENSION = 'PLAYGRIFBALL_rock';
/** The rocks' name in a material's program cache key (joinShader: a program is shared only by materials patched alike). */
export const ROCK_PATCH = 'gameRocks';
const LAYERS = 3;
/** The most pixels a side a repeating picture is drawn at. The game's are 2048 and 4096: at 1024 a far cliff lost its grain. */
export const ROCK_SIDE = 2048;
const PICTURES = ['weights', 'control0', 'bumps0', 'control1', 'bumps1', 'control2', 'bumps2'] as const;
type Picture = typeof PICTURES[number];
/** The pictures that repeat over a rock, as packRocks takes them: layer k's control picture is 2 k, its normal picture 2 k + 1. */
const STACKED = PICTURES.slice(1) as Exclude<Picture, 'weights'>[];

interface RockLayer {
  second: boolean;
  scale: number[];
  offset: number[];
  bumpsScale: number[];
  bumpsOffset: number[];
  colors: number[][];
  rough: number[];
  strength: number;
}
export interface RockExtension {
  strength: number;
  layers: RockLayer[];
  textures: Record<Picture, number> & { own?: number };
}

const numbers = (value: unknown, count: number): value is number[] => Array.isArray(value) && value.length >= count && value.slice(0, count).every(Number.isFinite);

/** A material's rock, as the render service wrote it; null when it has none or something of it is missing. */
export function readRock(material: Material): RockExtension | null {
  const found = (material.userData?.['gltfExtensions'] as Record<string, unknown> | undefined)?.[ROCK_EXTENSION] as Partial<RockExtension> | undefined;
  if (!found || !Number.isFinite(found.strength) || !Array.isArray(found.layers) || found.layers.length !== LAYERS) return null;
  const whole = found.layers.every(layer => layer && numbers(layer.scale, 2) && numbers(layer.offset, 2) && numbers(layer.bumpsScale, 2) && numbers(layer.bumpsOffset, 2)
    && numbers(layer.rough, 2) && Number.isFinite(layer.strength) && Array.isArray(layer.colors) && layer.colors.length === 3 && layer.colors.every(c => numbers(c, 3)));
  const pictures = PICTURES.every(name => Number.isInteger(found.textures?.[name]));
  return whole && pictures ? found as RockExtension : null;
}

/** The layers' part of the vertex shader: the mesh's first texture coordinates, for the layers that repeat over them. */
export const ROCK_VERTEX = /* glsl */ `varying vec2 vRockUv;
`;
/** How an object turns the model's own axes into the view's, for a rock whose own normals are in those. */
export const ROCK_OWN_VERTEX = /* glsl */ `varying mat3 vRockTurn;
`;
export const ROCK_OWN_PLACE = /* glsl */ `
	vRockTurn = mat3( modelViewMatrix );
	#ifdef USE_INSTANCING
		vRockTurn = vRockTurn * mat3( instanceMatrix );
	#endif`;
/** What the fragment shader declares: the rock's pictures and its layers' numbers, and the game's turn of one normal onto another. */
export const ROCK_FRAGMENT = /* glsl */ `#ifndef ROCK_MIP
#define ROCK_MIP
#endif
varying vec2 vRockUv;
uniform sampler2D rockWeights;
// layer k: its control picture, and in alpha its normal picture's x; the last: the three normal pictures' y
uniform highp sampler2DArray rockPictures;
// scale and offset of each layer's control picture and of its normal picture
uniform vec4 rockFrame[ 3 ];
uniform vec4 rockBumpsFrame[ 3 ];
// each layer's bottom, middle and top color
uniform vec3 rockColors[ 9 ];
// each layer's roughness for black, roughness for white, normal strength, and 1 when it is read through the rock's own coordinates
uniform vec4 rockLayer[ 3 ];
uniform float rockOwnStrength;
// v turned the way a turns onto b (the game's quaternion between two normals)
vec3 rockTurn( vec3 a, vec3 b, vec3 v ) {
	float along = 1.0 + dot( a, b );
	float len = sqrt( max( 2.0 * along, 1e-8 ) );
	vec3 axis = cross( a, b ) / len;
	float w = along / len;
	return 2.0 * axis * dot( axis, v ) + 2.0 * w * cross( axis, v ) + ( w * w - dot( axis, axis ) ) * v;
}
vec3 rockColor( int layer, float where ) {
	float low = clamp( 1.0 - 2.0 * where, 0.0, 1.0 ), high = clamp( 2.0 * where - 1.0, 0.0, 1.0 );
	return rockColors[ layer * 3 ] * low + rockColors[ layer * 3 + 1 ] * ( 1.0 - low - high ) + rockColors[ layer * 3 + 2 ] * high;
}
// the frame of a set of coordinates on a surface: the way u runs, the way v does (down the picture) and the normal, each one long
mat3 rockFrameOf( vec3 at, vec3 surface, vec2 uv ) {
	vec3 px = dFdx( at ), py = dFdy( at );
	vec2 ux = dFdx( uv ), uy = dFdy( uv );
	float turned = ux.x * uy.y - uy.x * ux.y;
	vec3 u = ( px * uy.y - py * ux.y ) * sign( turned ), v = ( py * ux.x - px * uy.x ) * sign( turned );
	u -= surface * dot( surface, u );
	float size = length( u );
	// no way for u to run (a triangle with one place in the picture): no bumps along it
	if ( size == 0.0 ) return mat3( vec3( 0.0 ), vec3( 0.0 ), surface );
	u /= size;
	vec3 across = cross( surface, u );
	return mat3( u, dot( across, v ) < 0.0 ? - across : across, surface );
}
// a layer's normal in the view: its picture's x and y (y down the picture) in the frame of the coordinates it is read through
vec3 rockBump( vec2 stored, float strength, mat3 frame ) {
	vec2 slope = ( stored * 2.0 - 1.0 ) * strength;
	return frame * vec3( slope, sqrt( clamp( 1.0 - dot( slope, slope ), 0.0, 1.0 ) ) );
}
`;
/** After the material's own normal picture (the rock's own normal): the layers laid as the game lays them. */
export const ROCK_SURFACE = /* glsl */ `
	{
		vec3 rockFlat = nonPerturbedNormal;
		mat3 rockFirst = rockFrameOf( - vViewPosition, rockFlat, vRockUv );
		mat3 rockSecond = rockFrameOf( - vViewPosition, rockFlat, vNormalMapUv );
		vec2 rockOver = texture2D( rockWeights, vNormalMapUv ).rg;
		#define ROCK_UV( k ) ( rockLayer[ k ].w > 0.5 ? vNormalMapUv : vRockUv )
		#define ROCK_FRAME( k ) ( rockLayer[ k ].w > 0.5 ? rockSecond : rockFirst )
		#define ROCK_CONTROL( k ) texture( rockPictures, vec3( ROCK_UV( k ) * rockFrame[ k ].xy + rockFrame[ k ].zw, float( k ) ) ROCK_MIP )
		#define ROCK_BUMPS_AT( k ) ( ROCK_UV( k ) * rockBumpsFrame[ k ].xy + rockBumpsFrame[ k ].zw )
		#define ROCK_ALONG( k, c ) c.a
		#ifdef ROCK_BUMPS_APART
			#undef ROCK_ALONG
			#define ROCK_ALONG( k, c ) texture( rockPictures, vec3( ROCK_BUMPS_AT( k ), float( k ) ) ROCK_MIP ).a
		#endif
		vec4 rockC0 = ROCK_CONTROL( 0 ), rockC1 = ROCK_CONTROL( 1 ), rockC2 = ROCK_CONTROL( 2 );
		vec3 rockN0 = rockBump( vec2( ROCK_ALONG( 0, rockC0 ), texture( rockPictures, vec3( ROCK_BUMPS_AT( 0 ), 3.0 ) ROCK_MIP ).r ), rockLayer[ 0 ].z, ROCK_FRAME( 0 ) );
		vec3 rockN1 = rockBump( vec2( ROCK_ALONG( 1, rockC1 ), texture( rockPictures, vec3( ROCK_BUMPS_AT( 1 ), 3.0 ) ROCK_MIP ).g ), rockLayer[ 1 ].z, ROCK_FRAME( 1 ) );
		vec3 rockN2 = rockBump( vec2( ROCK_ALONG( 2, rockC2 ), texture( rockPictures, vec3( ROCK_BUMPS_AT( 2 ), 3.0 ) ROCK_MIP ).b ), rockLayer[ 2 ].z, ROCK_FRAME( 2 ) );
		// roughness: red times the layer's white plus its black; occlusion: green, as strong as the layer's normals (at most 1)
		#define ROCK_ROUGH( k, c ) ( c.r * rockLayer[ k ].y + rockLayer[ k ].x )
		#define ROCK_SHADE( k, c ) clamp( clamp( rockLayer[ k ].z, 0.0, 1.0 ) * ( c.g - 1.0 ) + 1.0, 0.0, 1.0 )
		vec3 rockUnder = mix( rockColor( 0, rockC0.b ), rockColor( 1, rockC1.b ), rockOver.r );
		vec3 rockTop = rockColor( 2, rockC2.b );
		// the third layer's color over the others' as a hard light: under a half it multiplies, over it screens
		vec3 rockLaid = mix( 1.0 - 2.0 * ( 1.0 - rockTop ) * ( 1.0 - rockUnder ), 2.0 * rockTop * rockUnder, step( rockTop, vec3( 0.5 ) ) );
		diffuseColor.rgb = mix( rockUnder, rockLaid, rockOver.g );
		roughnessFactor = clamp( mix( mix( ROCK_ROUGH( 0, rockC0 ), ROCK_ROUGH( 1, rockC1 ), rockOver.r ), ROCK_ROUGH( 2, rockC2 ), rockOver.g ), 0.0, 1.0 );
		float rockShade = mix( mix( ROCK_SHADE( 0, rockC0 ), ROCK_SHADE( 1, rockC1 ), rockOver.r ), ROCK_SHADE( 2, rockC2 ), rockOver.g );
		vec3 rockLayers = mix( rockN0, rockN1, rockOver.r );
		rockLayers = mix( rockLayers, rockTurn( rockFlat, rockN2, rockLayers ), rockOver.g );
		#ifdef ROCK_OWN
			// the picture's axes are the game's, z up: the file's x, z and -y
			vec3 rockModel = texture2D( normalMap, vNormalMapUv ).xzy * 2.0 - 1.0;
			normal = normalize( vRockTurn * vec3( rockModel.xy, - rockModel.z ) );
		#endif
		normal = normalize( rockTurn( rockFlat, normal * rockOwnStrength, rockLayers ) );
		#ifdef GAME_AO
			gameAoGrain = rockShade;
		#endif
	}
`;

/** A rock's pictures as its shader reads them: its weights, the six that repeat over it as one array texture, and its own normals in the model's axes when the file has them. */
export interface RockPictures { weights: Texture, stack: Texture, own?: Texture }

const NORMALS = '#include <normal_fragment_maps>', PLACED = '#include <uv_vertex>', VIEWED = '#include <project_vertex>';

/** What a rock's normals are drawn from: the picture of its own, and its layers' (rockUniforms), read apart where they repeat otherwise. */
export interface RockRelief {
  own: Texture, uniforms: Record<string, { value: unknown }>, apart: boolean,
  /** What the shader is changed with besides, when several rocks share it (gameSharedLooks.ts). */
  shared?: (shader: { uniforms: Record<string, { value: unknown }>, vertexShader: string, fragmentShader: string }) => void,
}
const reliefs = new WeakMap<Material, RockRelief>();
/** Says what a material draws its relief from. */
export const setRelief = (material: Material, relief: RockRelief): void => { reliefs.set(material, relief); };
/** A rock's relief, when its material draws it from the file's own pictures. */
export const reliefOf = (material: Material | Material[]): RockRelief | undefined => (Array.isArray(material) ? undefined : reliefs.get(material));

/**
 * What draws a rock's normals for the light probes and the occlusion (gameAo.ts): its sculpted relief and its layers' bumps.
 * EXACT: the game's passes read the normals its rock shader wrote. Without them a cliff's cracks stood in even light, a fifth
 * too faint. OURS: the bumps are read a step coarser (ROCK_MIP), as the light is worked out at half the picture's size.
 */
export function reliefNormals(THREE: Three, relief: RockRelief): InstanceType<Three['MeshNormalMaterial']> {
  const material = new THREE.MeshNormalMaterial({ side: THREE.DoubleSide, normalMap: relief.own, normalMapType: THREE.ObjectSpaceNormalMap });
  joinShader(material, `rock-relief${relief.apart ? ':apart' : ''}${relief.shared ? ':shared' : ''}`, shader => {
    laid(shader, relief);
    // The surface's place in the view, which this material's shader does not have, and a roughness nobody reads
    const vertex = shader.vertexShader.replace(OWN_NORMAL, GAME_NORMAL).replace(VIEWED, `${VIEWED}\n\tvViewPosition = - mvPosition.xyz;`);
    shader.vertexShader = `varying vec3 vViewPosition;\n${vertex}`;
    shader.fragmentShader = `#define ROCK_MIP , 1.0\nvarying vec3 vViewPosition;\nfloat roughnessFactor = 1.0;\n${shader.fragmentShader}`;
    relief.shared?.(shader);
  });
  return material;
}

/** The uniforms of one rock's layers: its weights picture, its stacked pictures and its layers' numbers. */
export function rockUniforms(THREE: Three, rock: RockExtension, pictures: RockPictures): Record<string, { value: unknown }> {
  const layers = rock.layers;
  return {
    rockWeights: { value: pictures.weights }, rockPictures: { value: pictures.stack },
    rockFrame: { value: layers.map(l => new THREE.Vector4(l.scale[0], l.scale[1], l.offset[0], l.offset[1])) },
    rockBumpsFrame: { value: layers.map(l => new THREE.Vector4(l.bumpsScale[0], l.bumpsScale[1], l.bumpsOffset[0], l.bumpsOffset[1])) },
    rockColors: { value: layers.flatMap(l => l.colors.map(c => new THREE.Vector3(c[0], c[1], c[2]))) },
    rockLayer: { value: layers.map(l => new THREE.Vector4(l.rough[0], l.rough[1], l.strength, l.second ? 1 : 0)) },
    rockOwnStrength: { value: rock.strength },
  };
}

/** Puts a rock's surface into a shader that has three.js's chunks. */
function laid(shader: { uniforms: object, vertexShader: string, fragmentShader: string }, { own, uniforms, apart }: Omit<RockRelief, 'own'> & { own?: Texture }): void {
  Object.assign(shader.uniforms, uniforms);
  const [vertex, place, turned] = own ? [ROCK_OWN_VERTEX, ROCK_OWN_PLACE, `#define ROCK_OWN\n${ROCK_OWN_VERTEX}`] : ['', '', ''];
  shader.vertexShader = ROCK_VERTEX + vertex + shader.vertexShader.replace(PLACED, `${PLACED}\n\tvRockUv = uv;${place}`);
  shader.fragmentShader = (apart ? '#define ROCK_BUMPS_APART\n' : '') + turned + ROCK_FRAGMENT + shader.fragmentShader.replace(NORMALS, NORMALS + ROCK_SURFACE);
}

/** Joins the layers to a rock material's shader; its baked colors, occlusion and roughness, which the layers stand for, are let go. */
function layRock(THREE: Three, material: Standard, rock: RockExtension, pictures: RockPictures): void {
  const uniforms = rockUniforms(THREE, rock, pictures);
  // Released with the model, as a coating's are (releaseModel)
  Object.assign(material, { uniforms });
  const apart = rock.layers.some(l => `${l.scale}|${l.offset}` !== `${l.bumpsScale}|${l.bumpsOffset}`);
  const baked = new Set([material.map, material.aoMap, material.roughnessMap, material.metalnessMap].filter((t): t is Texture => !!t));
  material.map = material.aoMap = material.roughnessMap = material.metalnessMap = null;
  for (const texture of baked) texture.dispose();
  // A rock is no metal (EXACT: the service bakes none). The baked picture said so, over glTF's default of 1: with the
  // picture gone and the 1 left, a rock was all metal, with no diffuse light, and black wherever the sun did not reach
  material.metalness = 0;
  if (pictures.own) {
    // In the place of the baked one: the fragment shader has no room for another picture
    material.normalMap?.dispose();
    material.normalMap = pictures.own;
    reliefs.set(material, { own: pictures.own, uniforms, apart });
  }
  material.color.setRGB(1, 1, 1);
  joinShader(material, `${ROCK_PATCH}${pictures.own ? ':own' : ''}${apart ? ':apart' : ''}`, shader => {
    if (!shader.fragmentShader.includes(NORMALS) || !shader.vertexShader.includes(PLACED)) return;
    laid(shader, { own: pictures.own, uniforms, apart });
  });
}

/**
 * The six pictures that repeat over a rock (control, normal, control, ... : STACKED) as the four layers its shader reads.
 * Each is drawn at the largest one's side, at most ROCK_SIDE. A picture that did not come is left black.
 */
export function packRocks(pictures: (ImageBitmap | null)[]): { side: number, data: Uint8Array<ArrayBuffer> } {
  const side = Math.min(ROCK_SIDE, Math.max(1, ...pictures.map(p => (p ? Math.max(p.width, p.height) : 1))));
  const layer = side * side * 4, data = new Uint8Array(layer * (LAYERS + 1));
  const draw = new OffscreenCanvas(side, side).getContext('2d', { willReadFrequently: true })!;
  draw.imageSmoothingQuality = 'high';
  pictures.forEach((picture, n) => {
    if (!picture) return;
    draw.drawImage(picture, 0, 0, side, side);
    const from = draw.getImageData(0, 0, side, side).data, k = n >> 1, at = k * layer;
    if (n % 2) for (let i = 0; i < layer; i += 4) { data[at + i + 3] = from[i]; data[LAYERS * layer + i + k] = from[i + 1]; }
    else for (let i = 0; i < layer; i += 4) { data[at + i] = from[i]; data[at + i + 1] = from[i + 1]; data[at + i + 2] = from[i + 2]; }
  });
  return { side, data };
}

/**
 * The pictures at `indices` packed into one array texture (packRocks), with mipmaps. They are numbers, not colors: read as
 * they are stored, whatever color space a picture is marked with. Their own copies go.
 */
async function stackPictures(THREE: Three, indices: number[], loadTexture: (index: number) => Promise<Texture>, anisotropy: number): Promise<Texture> {
  const textures = await Promise.all(indices.map(index => loadTexture(index)));
  const { side, data } = packRocks(textures.map(texture => (texture.image ?? null) as ImageBitmap | null));
  const stack = new THREE.DataArrayTexture(data, side, side, LAYERS + 1);
  stack.wrapS = stack.wrapT = THREE.RepeatWrapping;
  stack.minFilter = THREE.LinearMipmapLinearFilter;
  stack.magFilter = THREE.LinearFilter;
  stack.generateMipmaps = true;
  stack.needsUpdate = true;
  stack.anisotropy = anisotropy;
  // The numbers go once the GPU has them, as a picture's decoded copy does (closeOnUpload): they are 67 MB at 2048 a side
  stack.onUpdate = () => { stack.image = { data: null, width: side, height: side, depth: LAYERS + 1 }; };
  for (const texture of new Set(textures)) texture.dispose();
  return stack;
}

/**
 * Lays the layers of every rock under `root` that carries the extension and has its own normal picture, on a device
 * with room for it (the caller decides: a phone keeps the baked rock). `loadTexture` gives a picture of the file by
 * its texture's number. A rock whose pictures fail to load keeps its baked look. Returns how many materials it laid.
 */
export async function applyGameRocks(THREE: Three, root: Object3D, loadTexture: (index: number) => Promise<Texture>, log: Pick<AppLog, 'warn'>, anisotropy = 1): Promise<number> {
  const materials = new Set<Standard>();
  root.traverse(part => {
    const mesh = part as Mesh;
    if (!mesh.isMesh) return;
    for (const material of Array.isArray(mesh.material) ? mesh.material : [mesh.material]) {
      const standard = material as Standard;
      if (standard.isMeshStandardMaterial && standard.normalMap && readRock(standard)) materials.add(standard);
    }
  });
  // Rocks that repeat the same pictures (every rock of a map does) read one stack of them
  const stacks = new Map<string, Promise<Texture>>();
  const stackOf = (rock: RockExtension): Promise<Texture> => {
    const indices = STACKED.map(name => rock.textures[name]), key = indices.join();
    if (!stacks.has(key)) stacks.set(key, stackPictures(THREE, indices, loadTexture, anisotropy));
    return stacks.get(key)!;
  };
  let laid = 0;
  for (const material of materials) {
    const rock = readRock(material)!;
    try {
      const [weights, stack, own] = await Promise.all([loadTexture(rock.textures.weights), stackOf(rock), Number.isInteger(rock.textures.own) ? loadTexture(rock.textures.own!) : undefined]);
      weights.wrapS = weights.wrapT = THREE.RepeatWrapping;
      weights.anisotropy = anisotropy;
      if (own) {
        own.wrapS = own.wrapT = THREE.RepeatWrapping;
        own.anisotropy = anisotropy;
        own.channel = material.normalMap!.channel;
        own.colorSpace = THREE.NoColorSpace;
      }
      layRock(THREE, material, rock, { weights, stack, own });
      laid++;
    } catch (error) {
      log.warn('A rock\'s layers did not load: its baked look stays', error);
    }
  }
  return laid;
}
