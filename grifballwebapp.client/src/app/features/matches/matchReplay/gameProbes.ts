/**
 * Halo Infinite's baked light probes on the real court: how much of the sky each place sees, and the sun's light that
 * its surroundings bounce onto it. A Forge map's author bakes them; Halo keeps them beside the map's own file
 * (`lightprobes.blob`), and the court's file carries them as `environment.lightProbes` (none in a phone's
 * copy).
 *
 * EXACT (the probe pass, compute shader shbc -712368761; the constants of its regions, 0x140afe45c; the pass that
 * applies it, pixel shader shbc 975957751; the map's file):
 * - the probes stand in a box, spacing = (max - min) / count, the first half a spacing in. A pixel takes the eight
 *   round it. Each probe holds three octahedral pictures with a one-texel border: the bounced light (8 x 8), the square
 *   root of the sky's visibility (8 x 8), and the distance to what it sees with its square (16 x 16);
 * - a probe's weight is its trilinear share (each axis at least 0.001) times ((the way to it).n / 2 + 1/2)^2 + 0.2,
 *   times how likely the pixel is not behind something: the distance from the probe to the pixel, moved by
 *   4 x the way to the camera + n, against the distances' mean and variance (Chebyshev's bound, cubed). Under 0.2 the
 *   whole is 25 k^3;
 * - light = the level's sky x visibility + bounce x static tint, each scaled by the distance to the camera (the level's
 *   Indirect Lighting scalars, gameAmbient.ts's SKY_VISIBILITY): `gameProbeLight`, for gameAmbient.ts;
 * - the pass runs at half the picture's size and is spread over the whole by depth and normal (the same pass applies it).
 * Checked against ray casts of the court's file: the pictures' rows run from +y to -y.
 *
 * INFERRED: the map's Light Bounce Intensity stands in for the static tint's intensity (its flag 3; a plain copy). The
 * bounce holds the sun's light alone: its color is the sun's, not the sky's, so nothing is counted twice.
 *
 * REDUCED: the file's distances have 8 bits (their mean and their spread), the game's 16. The pass reads the pieces' own
 * normals and the rocks' whole relief, not the other normal maps' (gameAo.ts's picture; the game's has them). What that picture leaves out (leaves,
 * glass) takes the probes by vertex, and a sheet of a few corners as wide as the lake does not take them, but a lit pane does, at each pixel.
 */
import { DEPTH_GLSL } from './gameDepth';
import { PROBE_LIGHT, SKY_VISIBILITY } from './gameAmbient';
import { GAME_AXES, mapOverrides } from './gameSky';
import { joinShader } from './shaderPatch';

type Three = typeof import('three');
type Material = InstanceType<Three['Material']>;
type Mesh = InstanceType<Three['Mesh']>;
type Texture = InstanceType<Three['Texture']>;
type Triple = [number, number, number];

/** A court's light probes, as its file carries them. Lengths in the game's units (3.048 m), its axes (z up). */
export interface GameLightProbes {
  min: Triple;
  max: Triple;
  /** Probes along each axis: x is the fastest in the file, z the slowest. */
  count: Triple;
  /** How far either side of the box's faces their light fades: along the ground, and up. */
  fade: [number, number];
  /** What a distance's byte of 255 stands for, and a spread's. */
  farthest: number;
  widest: number;
  /** The probes' pictures (unpackProbes), deflated, in base64. */
  data: string;
  /** What the bounced light is multiplied by: the level's static tint times the map's bounce intensity. */
  tint: Triple;
}

/** The texels a side of a probe's light and sky pictures, and of its distances', with their borders. */
export const LIGHT_SIDE = 8;
export const DEPTH_SIDE = 16;
/** The probes' name in the program cache key of a material that takes them by vertex. */
export const PROBES_PATCH = 'game-probes';
/** The map's override flag of its Light Bounce Intensity (bit 3 of its Light & Atmosphere flags, field 11). */
const BOUNCE_FLAG = 3;
/** No more probes than a texture's side can hold on the smallest WebGL 2 device. */
const MOST = 128;

const record = (v: unknown): Record<string, unknown> => (v !== null && typeof v === 'object' ? v as Record<string, unknown> : {});
const finite = (v: unknown): v is number => typeof v === 'number' && Number.isFinite(v);
const triple = (v: unknown): Triple | null => (Array.isArray(v) && v.length === 3 && v.every(finite) ? [v[0], v[1], v[2]] as Triple : null);

/** The light probes in a court's environment; null when its file has none (a phone's copy), or not as this reads them. */
export function readGameLightProbes(environment: unknown): GameLightProbes | null {
  const raw = record(record(environment)['lightProbes']);
  const min = triple(raw['min']), max = triple(raw['max']), count = triple(raw['count']);
  const { fade, farthest, widest, data } = raw;
  if (!min || !max || !count || !count.every(n => Number.isInteger(n) && n >= 2 && n <= MOST) || !min.every((v, axis) => v < max[axis])) return null;
  if (!Array.isArray(fade) || fade.length !== 2 || !fade.every(v => finite(v) && v > 0) || !finite(farthest) || !finite(widest) || typeof data !== 'string') return null;
  const sky = record(record(record(environment)['dws'])['sky']), lighting = record(environment)['mapLighting'];
  const bounce = record(lighting)['lightBounceIntensity'], level = sky['staticTintIntensity'];
  const own = finite(bounce) && mapOverrides(lighting, 11, BOUNCE_FLAG);
  const given = finite(level) ? level : 1, strength = Math.max(0, own ? bounce : given);
  const tint = triple(sky['staticTint']) ?? [1, 1, 1];
  return { min, max, count, fade: [fade[0], fade[1]], farthest, widest, data, tint: [tint[0] * strength, tint[1] * strength, tint[2] * strength] };
}

/** The bytes that are deflated in `data`, a base64 text. */
async function inflated(data: string): Promise<Uint8Array> {
  const bytes = Uint8Array.from(atob(data), c => c.codePointAt(0)!);
  return new Uint8Array(await new Response(new Blob([bytes]).stream().pipeThrough(new DecompressionStream('deflate'))).arrayBuffer());
}

/** Which inner texel a border texel of an octahedral picture repeats: across the edge it lies on, mirrored about the edge's middle. */
export function borderOf(row: number, column: number, side: number): [number, number] {
  const last = side - 1, inside = (v: number) => (v === 0 ? 1 : last - 1);
  const edgeRow = row === 0 || row === last, edgeColumn = column === 0 || column === last;
  if (edgeRow && edgeColumn) return [last - inside(row), last - inside(column)];
  if (edgeRow) return [inside(row), last - column];
  if (edgeColumn) return [last - row, inside(column)];
  return [row, column];
}

/**
 * The probes' pictures as the file has them, laid out for the graphics card: a slice for each z, in it a tile for each
 * probe, x across and y up the rows, with the borders put back. The file: plane by plane, each probe's inner texels in
 * its order (rows first): the light's four bytes (R11F_G11F_B10F, lowest first), the sky's byte, the distances' mean
 * and their spread. Null when it is not as long as that.
 */
export function unpackProbes(bytes: Uint8Array, count: Triple, farthest: number, widest: number, toHalf: (v: number) => number) {
  const [nx, ny, nz] = count, probes = nx * ny * nz, light = (LIGHT_SIDE - 2) ** 2, depth = (DEPTH_SIDE - 2) ** 2;
  if (bytes.length !== probes * (light * 5 + depth * 2)) return null;
  const lit = new Uint32Array(probes * LIGHT_SIDE ** 2), sky = new Uint8Array(probes * LIGHT_SIDE ** 2), far = new Uint16Array(probes * DEPTH_SIDE ** 2 * 2);
  const plane = probes * light, distances = plane * 5, spreads = distances + probes * depth;
  // The place in a slice's rows of a texel of a probe's tile
  const place = (probe: number, side: number, row: number, column: number) => {
    const x = probe % nx, y = Math.floor(probe / nx) % ny, z = Math.floor(probe / (nx * ny));
    return ((z * ny + y) * side + row) * nx * side + x * side + column;
  };
  for (let probe = 0; probe < probes; probe++) {
    for (let row = 0; row < LIGHT_SIDE; row++) for (let column = 0; column < LIGHT_SIDE; column++) {
      const [r, c] = borderOf(row, column, LIGHT_SIDE), from = probe * light + (r - 1) * (LIGHT_SIDE - 2) + c - 1, to = place(probe, LIGHT_SIDE, row, column);
      lit[to] = (bytes[from] | bytes[from + plane] << 8 | bytes[from + plane * 2] << 16 | bytes[from + plane * 3] << 24) >>> 0;
      sky[to] = bytes[from + plane * 4];
    }
    for (let row = 0; row < DEPTH_SIDE; row++) for (let column = 0; column < DEPTH_SIDE; column++) {
      const [r, c] = borderOf(row, column, DEPTH_SIDE), from = probe * depth + (r - 1) * (DEPTH_SIDE - 2) + c - 1, to = place(probe, DEPTH_SIDE, row, column) * 2;
      const mean = bytes[distances + from] * farthest / 255, spread = bytes[spreads + from] * widest / 255;
      far[to] = toHalf(mean);
      far[to + 1] = toHalf(mean * mean + spread * spread);
    }
  }
  return { lit, sky, far };
}

/** The probes' uniforms, their three pictures on the graphics card; null when the file's are not as they should be. */
export async function gameProbeUniforms(THREE: Three, probes: GameLightProbes, floorMeters: number) {
  const { count: [nx, ny, nz], min, max } = probes;
  const pictures = unpackProbes(await inflated(probes.data), probes.count, probes.farthest, probes.widest, v => THREE.DataUtils.toHalfFloat(v));
  if (!pictures) return null;
  const texture = (data: ArrayBufferView, side: number, format: Texture['format'], type: Texture['type'], internal: Texture['internalFormat']) => {
    const made = new THREE.Data3DTexture(data as never, nx * side, ny * side, nz);
    made.format = format as never;
    made.type = type;
    made.internalFormat = internal;
    made.minFilter = made.magFilter = THREE.LinearFilter;
    made.unpackAlignment = 1;
    made.needsUpdate = true;
    return made;
  };
  return {
    gameProbeLit: { value: texture(pictures.lit, LIGHT_SIDE, THREE.RGBFormat, THREE.UnsignedInt101111Type, 'R11F_G11F_B10F') },
    gameProbeSky: { value: texture(pictures.sky, LIGHT_SIDE, THREE.RedFormat, THREE.UnsignedByteType, 'R8') },
    gameProbeFar: { value: texture(pictures.far, DEPTH_SIDE, THREE.RGFormat, THREE.HalfFloatType, 'RG16F') },
    gameProbeMin: { value: new THREE.Vector3(...min) },
    gameProbeMax: { value: new THREE.Vector3(...max) },
    gameProbeCount: { value: new THREE.Vector3(nx, ny, nz) },
    gameProbeFade: { value: new THREE.Vector2(...probes.fade) },
    gameProbeTint: { value: new THREE.Vector3(...probes.tint) },
    gameProbeFloor: { value: floorMeters },
  };
}
export type GameProbeUniforms = NonNullable<Awaited<ReturnType<typeof gameProbeUniforms>>>;

const f = (v: number) => (Number.isInteger(v) ? v.toFixed(1) : String(v));
const across = (value: string, from: number, to: number) => `clamp( ( ${value} - ${f(from)} ) / ${f(to - from)}, 0.0, 1.0 )`;

/**
 * GLSL: gameProbesAt(a scene place, its normal), both in the scene's axes: the bounced light (rgb) and the share of the
 * sky's light (a) there. Every line is the game's (see the top).
 */
export const PROBES_GLSL = /* glsl */ `
uniform highp sampler3D gameProbeLit, gameProbeSky, gameProbeFar;
uniform vec3 gameProbeMin, gameProbeMax, gameProbeCount, gameProbeTint;
uniform vec2 gameProbeFade;
uniform float gameProbeFloor;
// The game's axes, by a name of their own: the fog's vertex shader has them too
${GAME_AXES.replace('gameAxes', 'gameProbeAxes')}
vec2 gameProbeUv( vec3 way ) {
	way /= abs( way.x ) + abs( way.y ) + abs( way.z );
	vec2 at = way.z >= 0.0 ? way.xy : ( 1.0 - abs( way.yx ) ) * vec2( way.x >= 0.0 ? 1.0 : - 1.0, way.y >= 0.0 ? 1.0 : - 1.0 );
	return vec2( 0.5 + 0.5 * at.x, 0.5 - 0.5 * at.y );
}
// The place in the slices of a probe's picture, \`side\` texels a side with its border
vec3 gameProbeTexel( vec3 probe, vec2 uv, float side ) {
	return vec3( ( probe.xy + ( 1.0 + uv * ( side - 2.0 ) ) / side ) / gameProbeCount.xy, ( probe.z + 0.5 ) / gameProbeCount.z );
}
vec4 gameProbesAt( vec3 scenePlace, vec3 sceneNormal ) {
	vec3 P = gameProbeAxes( scenePlace + vec3( 0.0, gameProbeFloor, 0.0 ) ) / 3.048, n = gameProbeAxes( sceneNormal );
	vec3 eye = gameProbeAxes( cameraPosition + vec3( 0.0, gameProbeFloor, 0.0 ) ) / 3.048 - P;
	float away = length( eye ), open = 0.6 + 0.4 * n.z;
	vec3 spacing = ( gameProbeMax - gameProbeMin ) / gameProbeCount, fade = gameProbeFade.xxy;
	vec3 low = clamp( ( P - gameProbeMin + fade ) * 0.5 / fade, 0.0, 1.0 ), high = clamp( ( gameProbeMax + fade - P ) * 0.5 / fade, 0.0, 1.0 );
	float cover = low.x * low.y * low.z * high.x * high.y * high.z;
	vec4 light = vec4( 0.0 );
	if ( cover > 0.0 ) {
		float bias = min( 1.0, 0.1 * min( spacing.x, min( spacing.y, spacing.z ) ) ), weights = 0.0;
		vec3 toward = bias * ( 4.0 * eye / max( away, 0.0001 ) + n );
		vec3 at = ( P - gameProbeMin ) / spacing - 0.5, first = clamp( floor( at ), vec3( 0.0 ), gameProbeCount - 2.0 ), share = clamp( at - first, 0.0, 1.0 );
		vec2 facing = gameProbeUv( n );
		for ( int corner = 0; corner < 8; corner ++ ) {
			vec3 step3 = vec3( corner & 1, ( corner >> 1 ) & 1, ( corner >> 2 ) & 1 ), probe = first + step3;
			vec3 linear = max( vec3( 0.001 ), mix( 1.0 - share, share, step3 ) );
			vec3 from = P - ( gameProbeMin + ( probe + 0.5 ) * spacing );
			float facingIt = dot( - from, n ) / max( length( from ), 0.0001 ) * 0.5 + 0.5, k = facingIt * facingIt + 0.2;
			vec3 seen = from + toward;
			float far = length( seen );
			vec2 mean = texture( gameProbeFar, gameProbeTexel( probe, gameProbeUv( seen ), ${f(DEPTH_SIDE)} ) ).rg;
			if ( far > mean.x ) {
				float spread = max( 0.0, mean.y - mean.x * mean.x ) + 0.02, past = far - mean.x, chance = spread / ( spread + past * past );
				k *= max( 0.05, max( 0.0, chance * chance * chance - 0.07 ) * 1.0752688 );
			}
			if ( k < 0.2 ) k = 25.0 * k * k * k;
			k *= linear.x * linear.y * linear.z;
			vec3 texel = gameProbeTexel( probe, facing, ${f(LIGHT_SIDE)} );
			float sky = texture( gameProbeSky, texel ).r;
			light += k * vec4( texture( gameProbeLit, texel ).rgb, sky * sky );
			weights += k;
		}
		light *= cover / weights;
	}
	light.a += ( 1.0 - cover ) * open;
	// The level's scalars by the distance to the camera
	float depth = mix( ${f(SKY_VISIBILITY.depthNear)}, ${f(SKY_VISIBILITY.depthFar)}, ${across('away', SKY_VISIBILITY.depthNearAt, SKY_VISIBILITY.depthFarAt)} );
	float master = mix( ${f(SKY_VISIBILITY.masterNear)}, ${f(SKY_VISIBILITY.masterFar)}, ${across('away', SKY_VISIBILITY.masterNearAt, SKY_VISIBILITY.masterFarAt)} );
	return vec4( light.rgb * gameProbeTint * master, mix( open, light.a * depth, master ) );
}
`;

const VERTEX = /* glsl */ `
varying vec2 vUv;
void main() { vUv = uv; gl_Position = vec4( position.xy, 0.0, 1.0 ); }`;

/** The pass: each pixel of the pieces' depth and normals, at half the picture's size. */
export const PASS_FRAGMENT = /* glsl */ `
varying vec2 vUv;
${DEPTH_GLSL}
uniform sampler2D depthMap, normalMap;
uniform mat4 inverseProjection, cameraWorld;
${PROBES_GLSL}
void main() {
	float depth = texture2D( depthMap, vUv ).r;
	gl_FragColor = vec4( 0.0, 0.0, 0.0, 1.0 );
	if ( DEPTH_EMPTY( depth ) ) return;
	vec4 view = inverseProjection * vec4( vUv * 2.0 - 1.0, DEPTH_IN_CLIP( depth ), 1.0 );
	vec3 normal = normalize( texture2D( normalMap, vUv ).xyz * 2.0 - 1.0 );
	gl_FragColor = gameProbesAt( ( cameraWorld * vec4( view.xyz / view.w, 1.0 ) ).xyz, normalize( mat3( cameraWorld ) * normal ) );
}`;

/**
 * The pass's light over the whole picture. Exact: of the four half-size pixels round one, each counts by its bilinear
 * share x (1 - 10000 x the depths' relative difference squared) x (1 - 2 x the normals' difference squared); by the
 * share alone where none is left.
 */
export const SPREAD_FRAGMENT = /* glsl */ `
varying vec2 vUv;
${DEPTH_GLSL}
uniform sampler2D depthMap, normalMap, lightMap;
uniform vec2 half2;
float depthAt( vec2 uv ) { return abs( DEPTH_FAR - texture2D( depthMap, uv ).r ); }
vec3 normalAt( vec2 uv ) { return normalize( texture2D( normalMap, uv ).xyz * 2.0 - 1.0 ); }
void main() {
	float depth = depthAt( vUv );
	gl_FragColor = vec4( 0.0, 0.0, 0.0, 1.0 );
	if ( depth <= 0.0 ) return;
	vec3 normal = normalAt( vUv );
	vec2 at = vUv * half2 - 0.5, first = floor( at ), share = at - first;
	vec4 sum = vec4( 0.0 ), plain = vec4( 0.0 );
	float weights = 0.0;
	for ( int corner = 0; corner < 4; corner ++ ) {
		vec2 step2 = vec2( corner & 1, corner >> 1 ), uv = clamp( ( first + step2 + 0.5 ) / half2, 0.5 / half2, 1.0 - 0.5 / half2 );
		vec2 linear = mix( 1.0 - share, share, step2 );
		vec4 light = texture2D( lightMap, uv );
		float other = ( depthAt( uv ) - depth ) / depth;
		vec3 turned = normalAt( uv ) - normal;
		float bilinear = linear.x * linear.y, weight = bilinear * clamp( 1.0 - 10000.0 * other * other, 0.0, 1.0 ) * clamp( 1.0 - 2.0 * dot( turned, turned ), 0.0, 1.0 );
		sum += weight * light;
		plain += bilinear * light;
		weights += weight;
	}
	gl_FragColor = weights > 0.001 ? sum / weights : plain;
}`;

/** What the probes' pass draws from and to: the pieces' pictures (gameAo.ts), a full-screen quad's scene, and the layer the materials read. */
interface ProbePass {
  depth: Texture;
  normals: Texture;
  width: number;
  height: number;
  camera: InstanceType<Three['PerspectiveCamera']>;
  screen: (material: Material, target: InstanceType<Three['WebGLRenderTarget']>, layer?: number) => void;
  target: InstanceType<Three['WebGLRenderTarget']>;
  layer: number;
}

/** How a piece of the pass's picture reads its light there (gameAo.ts puts it in). */
export const PROBES_SEEN = 'gameProbeLight = texture( gameAoMap, vec3( gl_FragCoord.xy * gameAoTexel, 1.0 ) );';
/** A vertex shader's line after which its place in the view is known, and what is put there. */
export const VERTEX_AT = '#include <project_vertex>';
export const VERTEX_LIGHT = /* glsl */ `
	vGameProbes = gameProbesAt( cameraPosition + ( vec4( mvPosition.xyz, 0.0 ) * viewMatrix ).xyz, normalize( ( vec4( transformedNormal, 0.0 ) * viewMatrix ).xyz ) );`;

/** GLSL: the probes' light at this pixel, for a lit material of three.js's. */
export const PIXEL_LIGHT = 'gameProbeLight = gameProbesAt( cameraPosition - ( vec4( vViewPosition, 0.0 ) * viewMatrix ).xyz, normalize( ( vec4( normalize( vNormal ), 0.0 ) * viewMatrix ).xyz ) );';

/**
 * Whether a mesh's vertices stand near enough to each other to carry the probes' light between them: about as near as the
 * probes do (`spacing`, in meters). The lake is one sheet of four corners, hundreds of meters apart.
 */
export function closeEnough(THREE: Three, mesh: Mesh, spacing: number): boolean {
  const { geometry } = mesh, count = geometry.getAttribute('position')?.count ?? 0;
  if (count === 0) return false;
  if (!geometry.boundingSphere) geometry.computeBoundingSphere();
  const scale = mesh.getWorldScale(new THREE.Vector3());
  return (geometry.boundingSphere?.radius ?? 0) * Math.max(scale.x, scale.y, scale.z) / Math.sqrt(count) < spacing;
}

/** The probes at work: the pass over the solid pieces, and the join of the others' materials. */
export function gameProbes(THREE: Three, uniforms: GameProbeUniforms) {
  const passUniforms = {
    ...uniforms, depthMap: { value: null as Texture | null }, normalMap: { value: null as Texture | null },
    inverseProjection: { value: new THREE.Matrix4() }, cameraWorld: { value: new THREE.Matrix4() },
  };
  const small = new THREE.WebGLRenderTarget(1, 1, { type: THREE.HalfFloatType, format: THREE.RGBAFormat, minFilter: THREE.NearestFilter, magFilter: THREE.NearestFilter, depthBuffer: false });
  const spreadUniforms = {
    depthMap: passUniforms.depthMap, normalMap: passUniforms.normalMap, lightMap: { value: small.texture as Texture },
    half2: { value: new THREE.Vector2(1, 1) },
  };
  const pass = new THREE.ShaderMaterial({ vertexShader: VERTEX, fragmentShader: PASS_FRAGMENT, uniforms: passUniforms, depthTest: false, depthWrite: false });
  const spread = new THREE.ShaderMaterial({ vertexShader: VERTEX, fragmentShader: SPREAD_FRAGMENT, uniforms: spreadUniforms, depthTest: false, depthWrite: false });
  const ready = new WeakSet<Material>(), looked = new WeakSet<Mesh>();
  const spacing = 3.048 * (uniforms.gameProbeMax.value.x - uniforms.gameProbeMin.value.x) / uniforms.gameProbeCount.value.x;
  const joinMaterial = (material: Material) => {
    const kind = material as { isMeshStandardMaterial?: boolean, isMeshPhongMaterial?: boolean, isMeshLambertMaterial?: boolean };
    if (ready.has(material) || !(kind.isMeshStandardMaterial || kind.isMeshPhongMaterial || kind.isMeshLambertMaterial)) return;
    ready.add(material);
    joinShader(material, PROBES_PATCH, shader => {
      if (!shader.vertexShader.includes(VERTEX_AT) || !shader.fragmentShader.includes('void main() {')) return;
      Object.assign(shader.uniforms, uniforms);
      shader.vertexShader = `varying vec4 vGameProbes;\n${PROBES_GLSL}${shader.vertexShader.replace(VERTEX_AT, VERTEX_AT + VERTEX_LIGHT)}`;
      shader.fragmentShader = `varying vec4 vGameProbes;\n${PROBE_LIGHT}${shader.fragmentShader.replace(PROBES_SEEN, '').replace('void main() {', 'void main() {\n\tgameProbeLight = vGameProbes;')}`;
    });
  };
  /** A pane too wide for its corners to carry the light takes it at each pixel: its shader has the room for three pictures more. */
  const joinPane = (material: Material) => {
    if (ready.has(material) || !(material as { isMeshStandardMaterial?: boolean }).isMeshStandardMaterial) return;
    ready.add(material);
    joinShader(material, `${PROBES_PATCH}-pane`, shader => {
      if (!shader.fragmentShader.includes('void main() {') || !shader.fragmentShader.includes('vViewPosition')) return;
      Object.assign(shader.uniforms, uniforms);
      const lit = shader.fragmentShader.replace('void main() {', `${PROBES_GLSL}void main() {\n\t${PIXEL_LIGHT}`);
      shader.fragmentShader = `${PROBE_LIGHT}${lit}`;
    });
  };
  return {
    draw({ depth, normals, width, height, camera, screen, target, layer }: ProbePass) {
      const across2 = Math.max(1, Math.ceil(width / 2)), down = Math.max(1, Math.ceil(height / 2));
      if (small.width !== across2 || small.height !== down) small.setSize(across2, down);
      spreadUniforms.half2.value.set(across2, down);
      passUniforms.depthMap.value = depth;
      passUniforms.normalMap.value = normals;
      passUniforms.inverseProjection.value.copy(camera.projectionMatrixInverse);
      passUniforms.cameraWorld.value.copy(camera.matrixWorld);
      screen(pass, small);
      screen(spread, target, layer);
    },
    /** The lit materials of a mesh the pass does not see (leaves, glass, what lies past the far plane) take the probes' light at its vertices. */
    join(mesh: Mesh) {
      if (looked.has(mesh)) return;
      looked.add(mesh);
      const materials = Array.isArray(mesh.material) ? mesh.material : [mesh.material];
      if (closeEnough(THREE, mesh, spacing)) materials.forEach(material => joinMaterial(material));
      else materials.filter(material => material.transparent).forEach(pane => joinPane(pane));
    },
    dispose() {
      small.dispose();
      pass.dispose();
      spread.dispose();
      for (const picture of [uniforms.gameProbeLit, uniforms.gameProbeSky, uniforms.gameProbeFar]) picture.value.dispose();
    },
  };
}
export type GameProbes = ReturnType<typeof gameProbes>;
