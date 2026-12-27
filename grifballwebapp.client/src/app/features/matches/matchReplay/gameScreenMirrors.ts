/**
 * Halo Infinite's screen-space reflections: what a smooth surface near the camera mirrors is looked for in the picture of
 * the frame before, and takes the cubemap's place where it is found (gameBakedMirrors.ts).
 *
 * EXACT (compute shader shbc 1704859930, which takes the light at a ray's end, and 706219555, which puts it in; the
 * level's "Deferred Reflections" settings; on from the game's medium quality up):
 * - the light mirrored = mix(the cubemaps', the last frame's where the ray ends, confidence), under the same Fresnel term
 *   and the same share of the contact shading;
 * - confidence = the least of two: how far the ray's end lies from the picture's edge (a smoothstep over a tenth of the
 *   picture, the nearer axis), and (1 - smoothstep(5, 15, the SURFACE's distance to the camera, in the game's units))^2 x
 *   0.8 x clamp(3.5 (1 - clamp(2.8 (N.V)^2))) x (1 - smoothstep(0.4, 0.5, roughness - 0.05)). So nothing beyond 46 m,
 *   and nothing seen from more than 37 degrees over the surface;
 * - the light is read the blurrier the rougher the surface and the longer the ray on the screen (`MIRRORED_LEVEL`), and
 *   weighed down where it is bright (tonemap strength 1, clamp 50; INFERRED: light / (1 + luminance), and back).
 *
 * OURS, not the game's: the ray goes in even steps over the screen and is halved to its end, where the game climbs a
 * pyramid of depths; one roughness, the court floor's, stands for every surface's in the blur, and the ray is about the
 * piece's own face (the pass sees no materials); at half the picture's size whatever the quality; and not at all from a
 * camera so high that no floor could show any. The floor's normal map throws each pixel's ray another way, which the
 * game's frames blend into a smear (each half of the last's, m_reprojectionFactor): here the mean of it is taken at once,
 * as wide as the floor's normals stray (`SCATTER`) and the wider the farther the ray went.
 */
import { DEPTH_GLSL } from './gameDepth';

type Three = typeof import('three');
type Material = InstanceType<Three['Material']>;
type Texture = InstanceType<Three['Texture']>;

/** Exact: the level's settings. Distances in the game's units (3.048 m). */
export const SCREEN_MIRRORS = { near: 5, far: 15, fadeToCubemap: 0.2, border: 0.1, roughness: 0.5, blurByDistance: 0.6, thickness: 0.08 } as const;
/** A floor under a camera this high (meters; the floor at 0) shows none: 46 m off it is seen from too far above (N.V over 0.6). */
export const HIGHEST = SCREEN_MIRRORS.far * 3.048 * 0.6;
/** Ours: the steps of a ray, and the halvings that find its end. */
export const RAY_STEPS = 40;
export const RAY_HALVINGS = 5;
/** Measured on the court's floor in shots 9, 11 and 12: how far a pixel's normal strays from the piece's face, a standard deviation. */
export const SCATTER = 0.02;
/** Ours: how many places of the smear are read to each side of its middle, out to this many deviations. */
const SMEAR = { taps: 4, reach: 2.2 } as const;
/** Ours: the roughness the blur is worked out for: the court's floor. */
const FLOOR_ROUGHNESS = 0.23;

const f = (v: number) => (Number.isInteger(v) ? v.toFixed(1) : String(v));
const VERTEX = 'varying vec2 vUv; void main() { vUv = uv; gl_Position = vec4( position.xy, 0.0, 1.0 ); }';
/** GLSL: how far what is drawn at a place of the picture lies along the view (`range`: the camera's near and far). */
const AWAY = `${DEPTH_GLSL}
float awayAt( vec2 uv ) { return 1.0 / mix( 1.0 / range.y, 1.0 / range.x, abs( DEPTH_FAR - textureLod( depthMap, uv, 0.0 ).r ) ); }`;
const LUMINANCE = 'vec3( 0.3086, 0.6094, 0.082 )';

/** The last frame at half its size, its bright light weighed down: what the blur's levels are made of. */
export const HALVED_FRAGMENT = /* glsl */ `
varying vec2 vUv;
uniform sampler2D frame;
void main() {
	vec3 light = min( max( texture2D( frame, vUv ).rgb, vec3( 0.0 ) ), vec3( 50.0 ) );
	gl_FragColor = vec4( light / ( 1.0 + dot( light, ${LUMINANCE} ) ), 1.0 );
}`;

/** GLSL: a ray's confidence and the ray's share of the whole way from the camera, in one number, and each of them back. */
const PACKED = `
float packed( float sure, float share ) { return floor( sure * 64.0 + 0.5 ) + min( share, 0.95 ); }
float sureOf( float both ) { return floor( both ) / 64.0; }`;

/** GLSL: the level (of the whole picture's pixels) the light is read at: a cone's width at the end of a ray \`along\` long, of the picture, and what the normal map strays sideways (\`strayed\`, pixels). */
export const MIRRORED_LEVEL = /* glsl */ `
float mirroredLevel( float along, float nv, float pixels, float strayed ) {
	float r = ${f(FLOOR_ROUGHNESS)} - 0.05, r4 = max( r * r * r * r, 0.001 );
	float open = tan( acos( exp2( - 2.0350 / ( 2.0 / r4 - 1.0 ) ) ) );
	float d = ${f(SCREEN_MIRRORS.blurByDistance)} * along, wide = max( 2.0 * d * open * mix( sqrt( r ), 1.0, clamp( 2.0 * nv, 0.0, 1.0 ) ), 1e-5 );
	return log2( max( length( vec2( pixels * d * ( sqrt( 4.0 * wide * wide + d * d ) - d ) / ( 4.0 * wide ), strayed ) ), 1e-4 ) );
}`;

/** The pass: the light a pixel's ray ends at (rgb), and the confidence in it, without the roughness's part, with the ray's share of the way (a). */
export const RAY_FRAGMENT = /* glsl */ `
varying vec2 vUv;
uniform highp sampler2D depthMap;
uniform sampler2D normalMap, halved;
uniform mat4 projection, inverseProjection, toLast;
uniform vec2 range, pixels;
uniform float turn;
${MIRRORED_LEVEL}
${PACKED}
${AWAY}
// How far into its first step a pixel's ray starts, another part each frame
float turned( vec2 p ) { return 0.5 + fract( 52.9829189 * fract( dot( p + 5.588238 * turn, vec2( 0.06711056, 0.00583715 ) ) ) ); }
void main() {
	gl_FragColor = vec4( 0.0 );
	float depth = textureLod( depthMap, vUv, 0.0 ).r;
	if ( DEPTH_EMPTY( depth ) ) return;
	vec4 place = inverseProjection * vec4( vUv * 2.0 - 1.0, DEPTH_IN_CLIP( depth ), 1.0 );
	vec3 P = place.xyz / place.w, V = normalize( P );
	float far = 1.0 - smoothstep( ${f(SCREEN_MIRRORS.near)}, ${f(SCREEN_MIRRORS.far)}, length( P ) / 3.048 );
	if ( far <= 0.0 ) return;
	vec3 n = normalize( textureLod( normalMap, vUv, 0.0 ).xyz * 2.0 - 1.0 );
	float nv = clamp( - dot( n, V ), 0.0, 1.0 );
	float sure = far * far * ${f(1 - SCREEN_MIRRORS.fadeToCubemap)} * clamp( 3.5 * ( 1.0 - clamp( 2.8 * nv * nv, 0.0, 1.0 ) ), 0.0, 1.0 );
	if ( sure <= 0.004 ) return;
	vec3 R = reflect( V, n );
	// The ray on the screen: from the pixel to where it leaves the picture (or passes the camera), its depth's inverse even along it
	float reach = R.z > 0.0 ? min( ( - range.x - P.z ) / R.z * 0.99, 2000.0 ) : 2000.0;
	vec3 Q = P + R * reach;
	vec4 end = projection * vec4( Q, 1.0 );
	vec2 to = end.xy / end.w * 0.5 + 0.5, way = to - vUv;
	vec2 leaves = ( mix( vec2( 0.0 ), vec2( 1.0 ), step( 0.0, way ) ) - vUv ) / ( sign( way ) * max( abs( way ), vec2( 1e-6 ) ) );
	float whole = min( 1.0, min( leaves.x, leaves.y ) );
	float near0 = - 1.0 / P.z, near1 = - 1.0 / Q.z;
	float size = length( way * whole * pixels );
	if ( size < 2.0 ) return;
	float each = whole / min( ${f(RAY_STEPS)}, size ), at = 0.0, before = 0.0;
	bool found = false;
	for ( int i = 0; i < ${RAY_STEPS}; i ++ ) {
		at = each * ( float( i ) + turned( gl_FragCoord.xy ) );
		if ( at > whole ) break;
		float ray = 1.0 / mix( near0, near1, at ), rayBefore = 1.0 / mix( near0, near1, before );
		float there = awayAt( vUv + way * at );
		// Behind what is drawn there, by no more than it is thick or the ray went deeper in this step
		if ( ray > there * 1.002 && min( ray, rayBefore ) < there * ${f(1 + SCREEN_MIRRORS.thickness)} ) {
			found = true;
			break;
		}
		before = at;
	}
	if ( ! found ) return;
	for ( int i = 0; i < ${RAY_HALVINGS}; i ++ ) {
		float mid = 0.5 * ( before + at );
		if ( 1.0 / mix( near0, near1, mid ) > awayAt( vUv + way * mid ) * 1.002 ) at = mid;
		else before = mid;
	}
	vec2 uv = vUv + way * at;
	float drawn = textureLod( depthMap, uv, 0.0 ).r, there = awayAt( uv );
	if ( DEPTH_EMPTY( drawn ) || abs( 1.0 / mix( near0, near1, at ) - there ) > there * ${f(SCREEN_MIRRORS.thickness)} ) return;
	// Where that stood in the last frame's picture
	vec4 hit = inverseProjection * vec4( uv * 2.0 - 1.0, DEPTH_IN_CLIP( drawn ), 1.0 ), was = toLast * vec4( hit.xyz / hit.w, 1.0 );
	vec2 from = was.xy / was.w * 0.5 + 0.5;
	vec2 inside = min( from, 1.0 - from ) / ${f(SCREEN_MIRRORS.border)};
	if ( was.w <= 0.0 || min( inside.x, inside.y ) <= 0.0 ) return;
	inside = clamp( inside, 0.0, 1.0 );
	inside = inside * inside * ( 3.0 - 2.0 * inside );
	float most = max( pixels.x, pixels.y );
	float ray = length( hit.xyz / hit.w - P ), share = ray / ( ray + length( P ) );
	float strayed = ${f(2.0 * SCATTER)} * nv * share * 0.5 * projection[ 1 ][ 1 ] * pixels.y;
	vec3 light = textureLod( halved, from, max( mirroredLevel( length( way * at * pixels ) / most, nv, most, strayed ) - 1.0, 0.0 ) ).rgb;
	gl_FragColor = vec4( light / max( 1.0 - dot( light, ${LUMINANCE} ), 0.02 ), packed( min( sure, min( inside.x, inside.y ) ), share ) );
}`;

/** The pass's picture smeared the way the floor's normals throw it: toward and away from the camera, which on the picture is along the face's normal. */
export const SMEARED_FRAGMENT = /* glsl */ `
varying vec2 vUv;
uniform sampler2D normalMap, mirrored;
uniform mat4 projection;
${PACKED}
void main() {
	vec4 own = textureLod( mirrored, vUv, 0.0 );
	vec3 n = textureLod( normalMap, vUv, 0.0 ).xyz * 2.0 - 1.0;
	// Where the pixel's own ray found nothing, a ray half the way long stands for it
	float share = own.a > 0.0 ? fract( own.a ) : 0.5, weights = 0.0;
	vec2 deviation = ${f(2 * SCATTER)} * share * 0.5 * vec2( projection[ 0 ][ 0 ], projection[ 1 ][ 1 ] ) * n.xy / max( length( n.xy ), 0.01 );
	vec4 sum = vec4( 0.0 );
	for ( int i = - ${SMEAR.taps}; i <= ${SMEAR.taps}; i ++ ) {
		float out2 = float( i ) * ${f(SMEAR.reach / SMEAR.taps)};
		vec2 uv = vUv + out2 * deviation;
		if ( min( uv.x, uv.y ) < 0.0 || max( uv.x, uv.y ) > 1.0 || dot( textureLod( normalMap, uv, 0.0 ).xyz * 2.0 - 1.0, n ) < 0.9 ) continue;
		vec4 light = textureLod( mirrored, uv, 0.0 );
		float weight = exp( - 0.5 * out2 * out2 ), sure = sureOf( light.a );
		sum += weight * vec4( light.rgb * sure, sure );
		weights += weight;
	}
	gl_FragColor = vec4( sum.rgb / max( sum.a, 1e-5 ), sum.a / max( weights, 1e-5 ) );
}`;

/** The pass's picture over the whole one: of the four round a pixel, by share, those at its depth. */
export const SPREAD_FRAGMENT = /* glsl */ `
varying vec2 vUv;
uniform highp sampler2D depthMap;
uniform sampler2D mirrored;
uniform vec2 half2, range;
${AWAY}
void main() {
	vec2 at = vUv * half2 - 0.5, first = floor( at ), share = at - first;
	float own = awayAt( vUv ), weights = 0.0;
	vec4 sum = vec4( 0.0 );
	for ( int corner = 0; corner < 4; corner ++ ) {
		vec2 step2 = vec2( corner & 1, corner >> 1 ), uv = clamp( ( first + step2 + 0.5 ) / half2, 0.5 / half2, 1.0 - 0.5 / half2 );
		vec2 linear = mix( 1.0 - share, share, step2 );
		float weight = linear.x * linear.y * clamp( 1.0 - 20.0 * abs( awayAt( uv ) - own ) / own, 0.0, 1.0 ) + 1e-5;
		vec4 light = textureLod( mirrored, uv, 0.0 );
		// The light counts by the confidence in it
		sum += weight * vec4( light.rgb * light.a, light.a );
		weights += weight;
	}
	gl_FragColor = vec4( sum.rgb / max( sum.a, 1e-5 ), sum.a / weights );
}`;

/** GLSL, in a material that mirrors a baked map's cubemaps: the last frame's light in their place, where the contact shading's picture has it. */
export const SCREEN_MIRRORED_GLSL = /* glsl */ `
				#ifdef GAME_AO
					vec4 gameScreen = texture( gameAoMap, vec3( gl_FragCoord.xy * gameAoTexel, 2.0 ) );
					envMapColor.rgb = mix( envMapColor.rgb, gameScreen.rgb, max( gameScreen.a, 0.0 ) * ( 1.0 - smoothstep( ${f(0.8 * SCREEN_MIRRORS.roughness)}, ${f(SCREEN_MIRRORS.roughness)}, roughness - 0.05 ) ) );
				#endif`;

/** What the pass draws from and to: the pieces' pictures (gameAo.ts), a full-screen quad's scene, and the layer the materials read. */
export interface MirrorPass {
  depth: Texture;
  normals: Texture;
  width: number;
  height: number;
  camera: InstanceType<Three['PerspectiveCamera']>;
  screen: (material: Material, target: unknown, layer?: number) => void;
  target: unknown;
  layer: number;
}

/** The game's reflections on the screen, of the frames drawn into `last` (what the display pass reads: the light, before the exposure). */
export function gameScreenMirrors(THREE: Three, last: InstanceType<Three['WebGLRenderTarget']>) {
  /** Whether the layer the materials read has nothing in it, at its size of now. */
  let empty = '';
  const float16 = { type: THREE.HalfFloatType, depthBuffer: false } as const;
  const halved = new THREE.WebGLRenderTarget(1, 1, { ...float16, minFilter: THREE.LinearMipmapLinearFilter, magFilter: THREE.LinearFilter, generateMipmaps: true });
  const small = new THREE.WebGLRenderTarget(1, 1, { ...float16, minFilter: THREE.NearestFilter, magFilter: THREE.NearestFilter });
  const smeared = small.clone();
  const range = { value: new THREE.Vector2() }, projection = { value: new THREE.Matrix4() }, normalMap = { value: null as Texture | null }, depthMap = { value: null as Texture | null };
  const pass = (name: string, fragmentShader: string, uniforms: Record<string, { value: unknown }>) => new THREE.ShaderMaterial({ name, vertexShader: VERTEX, fragmentShader, uniforms, depthTest: false, depthWrite: false });
  const halving = pass('game-mirrors-halved', HALVED_FRAGMENT, { frame: { value: last.texture } });
  const rays = pass('game-mirrors', RAY_FRAGMENT, {
    depthMap, normalMap, halved: { value: halved.texture }, projection, inverseProjection: { value: new THREE.Matrix4() },
    toLast: { value: new THREE.Matrix4() }, range, pixels: { value: new THREE.Vector2() }, turn: { value: 0 },
  });
  const smearing = pass('game-mirrors-smeared', SMEARED_FRAGMENT, { normalMap, mirrored: { value: small.texture }, projection });
  const spread = pass('game-mirrors-spread', SPREAD_FRAGMENT, { depthMap, mirrored: { value: smeared.texture }, half2: { value: new THREE.Vector2() }, range });
  const none = pass('game-mirrors-none', 'void main() { gl_FragColor = vec4( 0.0 ); }', {});
  /** The last frame's way from the world to its picture; null before there is one. */
  let was: InstanceType<Three['Matrix4']> | null = null, size = '', frames = 0;
  /** Whether `halved` has the last frame already, as it was before something was drawn over the court (take). */
  let taken = false;
  const looks = new THREE.Group(), plane = new THREE.PlaneGeometry(2, 2);
  for (const material of [halving, rays, smearing, spread]) looks.add(new THREE.Mesh(plane, material));
  const halve = (screen: MirrorPass['screen']) => {
    halved.setSize(Math.max(1, Math.ceil(last.width / 2)), Math.max(1, Math.ceil(last.height / 2)));
    screen(halving, halved);
  };
  return {
    /**
     * The frame as it is now is what the next one mirrors: for a frame that has more drawn over the court (a player's own
     * arms, a hand's length from the eye, which are nowhere near the floor that would show them).
     */
    take(screen: MirrorPass['screen']) {
      halve(screen);
      taken = true;
    },
    /** Something with each of its passes' materials, for their shaders to be made before the first frame that has one before it. */
    looks,
    /** The mirrored light of what `camera` sees, into the materials' layer. */
    draw({ depth, normals, width, height, camera, screen, target, layer }: MirrorPass) {
      const across = Math.max(1, Math.ceil(width / 2)), down = Math.max(1, Math.ceil(height / 2));
      const same = last.width === width && last.height === height;
      const now = `${width} ${height}`;
      if (was && same && size === now && camera.matrixWorld.elements[13] < HIGHEST) {
        empty = '';
        depthMap.value = depth;
        range.value.set(camera.near, camera.far);
        const to = rays.uniforms;
        normalMap.value = normals;
        projection.value.copy(camera.projectionMatrix);
        (to['inverseProjection'].value as InstanceType<Three['Matrix4']>).copy(camera.projectionMatrixInverse);
        (to['toLast'].value as InstanceType<Three['Matrix4']>).multiplyMatrices(was, camera.matrixWorld);
        (to['pixels'].value as InstanceType<Three['Vector2']>).set(width, height);
        to['turn'].value = frames++ % 8;
        (spread.uniforms['half2'].value as InstanceType<Three['Vector2']>).set(across, down);
        small.setSize(across, down);
        smeared.setSize(across, down);
        if (!taken) halve(screen);
        screen(rays, small);
        screen(smearing, smeared);
        screen(spread, target, layer);
      } else if (empty !== now) {
        screen(none, target, layer);
        empty = now;
      }
      taken = false;
      size = now;
      was = (was ?? new THREE.Matrix4()).multiplyMatrices(camera.projectionMatrix, camera.matrixWorldInverse);
    },
    /** A picture that mirrors nothing on the screen (a cubemap's face). */
    leave({ screen, target, layer }: Pick<MirrorPass, 'screen' | 'target' | 'layer'>) {
      screen(none, target, layer);
      empty = '';
    },
    dispose() {
      for (const thing of [halved, small, smeared, halving, rays, smearing, spread, none, plane]) thing.dispose();
    },
  };
}
export type GameScreenMirrors = ReturnType<typeof gameScreenMirrors>;
