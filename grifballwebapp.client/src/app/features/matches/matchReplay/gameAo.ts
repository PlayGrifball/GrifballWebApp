/**
 * Halo Infinite's contact shading on the real court: its screen-space ambient occlusion (GTAO, "GroundTruthAO") and the
 * way its lighting passes use it. The game is a deferred renderer: it works the occlusion out from the depth and the
 * normals of the solid pieces, then each kind of light takes its own share of it. This scene draws forward, so the same
 * is done in three steps: the solid pieces' depth and normals are drawn first (`draw`), the occlusion is worked out
 * from them as the game's shader does, and every lit solid material reads it where it is drawn and gives each kind of
 * light its share (`AO_LIGHTS`, `AO_AMBIENT`).
 *
 * EXACT (the game's shaders and tag values):
 * - the occlusion of one pixel (compute shader shbc -71967953, the 2-slice one of the three; cbGroundTruthAOConstants):
 *   2 slices a quarter turn apart, the first turned by the noise; 2 steps on each side of a slice; each step's horizon
 *   is the z of the normalized step from the pixel (the view's axis stands for the view vector), taken by its weight
 *   `saturate((a - |dz| / depth of the step) * b)`: the first step h = (max(-1, c1) + 1) * w1 - 1, the second
 *   h += (max(h, c2) - h) * w2; the slice's visibility is |n'| * (cos g + (h1 + h2) * sin g - cos(h1 - h2) *
 *   cos(h1 + h2 - g)) with the normal n' in the slice's plane, g its angle and both horizons kept within a quarter turn
 *   of it; the pixel's is the slices' sum x 0.25; the sky is 1; the arc cosine is the game's polynomial;
 * - the level's settings (dwsg -760765905, SSAO): GTAO Intensity 0.75, Sun AO 0.3, Spot Light AO 0.5, Omni Light AO
 *   0.98 (cbPerViewConstants pvAoParams);
 * - what takes it (the deferred lighting passes): a sun's diffuse light x 1 + 0.3 (ao - 1), a spot's x 1 + 0.5 (ao - 1),
 *   a point's x 1 + 0.98 (ao - 1); the sky's and the probes' diffuse light x ao, whole (the indirect irradiance pass);
 *   ao = min(the material's baked occlusion, the screen's);
 * - the sun's highlight takes the sun's share too: the deferred sun (compute shader shbc 1980331037) multiplies its
 *   specular by the same occlusion factor as its diffuse.
 * - the shader's constants (the render tunables the game registers at 0x140196b30.., their defaults; cb rows 7 and 13):
 *   OuterWorldRadius 0.177 and InnerWorldRadius 0 (a = outer, b = 1 / (outer - inner)); the step's depth in the weight
 *   kept between MinRadiusWorldDistance 4 and MaxRadiusWorldDistance 1000; the step on screen is 2 x clamp(1 / |P|,
 *   1 / 800, 1 / 400) x the row's step, |P| the pixel's distance from the camera: one size on screen for all that is
 *   nearer than 400 of the game's units (3.048 m each), which the whole court is; the noise moves the steps by
 *   1 + (noise - 0.5) x the row's noise strength, StrideNoiseIntensity 1;
 * - the row's steps (0x1405dbb54, `AO_STEP_ON_SCREEN`): FirstStep 50 and SecondStep 100 x StrideMultiplier 0.03 x the
 *   screen's size / the size of the picture the occlusion is worked out in, half the screen's (the shader gathers 2 x 2
 *   depths for each of its pixels): 3 and 6, shares of the picture's width across and of its height up.
 *   The game has 2 slices of 2 steps at low and medium quality (these), 3 of 3 at high and 4 of 4 at ultra (ThirdStep
 *   200, FourthStep 400). On the floor by the court's walls the three differ by about 0.02;
 * - it is worked out three times (`AO_LAYERS`, the qualities' hierarchyDepth 3, none skipped; 0x1408d8ab8), into pictures
 *   of a half, a quarter and an eighth of the screen, each one's steps reaching twice as far as the last's, and the three
 *   are MULTIPLIED: each is smoothed, spread over the next finer one by depth, and multiplied by it (compute shader shbc
 *   -1648353776);
 * - the product is raised to a power (compute shader shbc 140991082, finalIntensity): 3 / layers x the level's intensity
 *   0.75 x the quality's own multiplier, 1.35 at low and medium, 1 at high, 0.9 at ultra. With the medium steps drawn
 *   here it is 1.0125 (`AO_POWER`).
 *
 * INFERRED:
 * - that it takes the drawn normals: the game can also work them out from the depths (compute shader shbc 1359953799, by a
 *   switch at 0x1408d94c7 whose value was not found). MEASURED: with the drawn ones 20 of the game's pictures are met
 *   better (a mean error of 3.33 of 255, 3.53 with the others);
 * - the spot and point lights' share on their specular light, and the "specular occlusion" of the reflections: not
 *   followed in the game's shaders. Here those lights' specular is left alone and the reflections take three.js's own
 *   specular occlusion.
 *
 * OURS, not the game's: the noise is a 4 x 4 ordered pattern, not the game's blue-noise picture; a depth-aware average
 * over 4 x 4 pixels stands for the game's blur, its spreading and its filter over time; the coarse pictures read the
 * depths of the screen's own pixels, not averages of them; the
 * normals are the pieces' own and the rocks' whole relief (no other normal maps, the game's have them); see-through and cut-out pieces neither shade nor are shaded (the
 * game's are drawn after its lighting too).
 */
import { DEPTH_GLSL, flatCamera } from './gameDepth';
import { PROBE_LIGHT } from './gameAmbient';
import { isFarPiece } from './gameFar';
import { GameProbes, PROBES_SEEN } from './gameProbes';
import { reliefNormals, reliefOf, RockRelief } from './gameRocks';
import { GameScreenMirrors } from './gameScreenMirrors';
import { joinShader } from './shaderPatch';
import { shapeOf } from './gameWhole';

type Three = typeof import('three');
type Material = InstanceType<Three['Material']>;
type Object3D = InstanceType<Three['Object3D']>;
type Mesh = InstanceType<Three['Mesh']>;
type Camera = InstanceType<Three['PerspectiveCamera']>;
type Shader = { uniforms: Record<string, { value: unknown }>, vertexShader: string, fragmentShader: string };

/** Exact: the level's GTAO intensity, and the multiplier of it that goes with 2 slices of 2 steps (the game's medium quality). */
export const AO_INTENSITY = 0.75;
export const AO_QUALITY_MULTIPLIER = 1.35;
/** Exact: how many pictures of the occlusion are multiplied, each half as big as the last, the first half the screen's. */
export const AO_LAYERS = 3;
/** Exact: the power their product is raised to. */
export const AO_POWER = 3 / AO_LAYERS * AO_INTENSITY * AO_QUALITY_MULTIPLIER;
/** The contact shading's name in a lit material's program cache key. */
export const AO_PATCH = 'game-ao';
/** Exact: how much of the occlusion each kind of light's diffuse takes: 1 + share x (ao - 1). */
export const AO_LIGHTS = { sun: 0.3, spot: 0.5, omni: 0.98 } as const;
/** Exact: the sky's and the probes' diffuse light takes it whole. */
export const AO_AMBIENT = 1;
/** Exact: the game's arc cosine, sqrt(1 - |x|) x (c0 + c1 |x| + c2 x^2 + c3 |x|^3), mirrored below 0. */
export const ARC_COSINE = [1.57072878, -0.212114394, 0.0742610022, -0.0187292993] as const;

/** Exact: the game's unit, in meters. */
export const GAME_UNIT = 3.048;
/** Exact: the game's render tunables for it (their registered defaults), in the game's units. */
export const AO_TUNABLES = {
  outerWorldRadius: 0.177, innerWorldRadius: 0, strideMultiplier: 0.03, strideNoiseIntensity: 1,
  steps: [50, 100] as [number, number],
  maxStepWorldDistance: 400, minStepWorldDistance: 800, minRadiusWorldDistance: 4, maxRadiusWorldDistance: 1000,
};
export type AoTunables = typeof AO_TUNABLES;
/** Exact: how many of the screen's pixels one of a layer's pictures has across, and up. */
export const layerPixels = (layer: number): number => 2 ** (layer + 1);
/** Exact (see the top): a step on screen is 2 x clamp(1 / |P|, ..) x this, of the picture's width across and its height up. */
export const stepOnScreen = (step: number, layer = 0, tunables: AoTunables = AO_TUNABLES): number => step * tunables.strideMultiplier * layerPixels(layer);

/** OURS: how far apart two depths of one surface may lie for one to stand for the other, of the depth, for each pixel of the screen between them. */
export const AO_APART = 0.01;

/** What the passes ask of the renderer: WebGL's own. */
export interface AoRenderer {
  setRenderTarget(target: unknown, layer?: number): void;
  getRenderTarget(): unknown;
  getDrawingBufferSize(target: InstanceType<Three['Vector2']>): InstanceType<Three['Vector2']>;
  render(scene: Object3D, camera: InstanceType<Three['Camera']>): void;
  clear?(): void;
  autoClear?: boolean;
  shadowMap?: { autoUpdate?: boolean };
}

const VERTEX = /* glsl */ `
varying vec2 vUv;
void main() { vUv = uv; gl_Position = vec4(position.xy, 0.0, 1.0); }`;

/** The game's occlusion of a pixel (see the top): r the visibility, g the depth (for the averages). */
export const OCCLUSION = /* glsl */ `
precision highp float;
varying vec2 vUv;
${DEPTH_GLSL}
uniform sampler2D depthMap, normalMap;
uniform mat4 inverseProjection;
uniform vec2 size;      // of the picture, in pixels
uniform vec2 steps, falloff, limits, depths;
uniform float jitter, unit;
const float HALF_PI = 1.57079637, PI = 3.14159274;
vec3 viewAt(vec2 uv) {
  vec4 v = inverseProjection * vec4(uv * 2.0 - 1.0, DEPTH_IN_CLIP(texture2D(depthMap, uv).r), 1.0);
  return v.xyz / v.w;
}
float arcCosine(float x) {
  float a = abs(x);
  float r = (${ARC_COSINE[0]} + ${ARC_COSINE[1]} * a + ${ARC_COSINE[2]} * a * a + ${ARC_COSINE[3]} * a * a * a) * sqrt(1.0 - a);
  return x >= 0.0 ? r : PI - r;
}
// The horizon one way along a slice: the cosine of its angle from the view's axis
float horizon(vec3 P, vec2 uv, vec2 step1, vec2 step2) {
  vec3 S1 = viewAt(uv + step1), S2 = viewAt(uv + step2);
  float w1 = clamp((falloff.x - abs(S1.z - P.z) / clamp(-S1.z, depths.x, depths.y)) * falloff.y, 0.0, 1.0);
  float w2 = clamp((falloff.x - abs(S2.z - P.z) / clamp(-S2.z, depths.x, depths.y)) * falloff.y, 0.0, 1.0);
  vec3 D1 = S1 - P, D2 = S2 - P;
  float c1 = D1.z * inversesqrt(max(dot(D1, D1), 1e-12)), c2 = D2.z * inversesqrt(max(dot(D2, D2), 1e-12));
  float h = (max(-1.0, c1) + 1.0) * w1 - 1.0;
  return h + (max(h, c2) - h) * w2;
}
float slice(vec3 P, vec3 n, vec2 uv, float angle, vec2 scale) {
  vec2 way = vec2(cos(angle), sin(angle));
  vec2 step1 = way * scale * steps.x, step2 = way * scale * steps.y;
  float before = -arcCosine(horizon(P, uv, -step1, -step2));
  float after = arcCosine(horizon(P, uv, step1, step2));
  vec3 axis = vec3(way.y, -way.x, 0.0);
  vec3 inPlane = n - axis * dot(n, axis);
  float length_ = max(length(inPlane), 1e-5);
  float cosN = clamp(n.z / length_, 0.0, 1.0);
  float g = arcCosine(cosN) * sign(dot(vec3(way, 0.0), inPlane));
  float h1 = g + max(before - g, -HALF_PI), h2 = g + min(after - g, HALF_PI);
  return (cosN + (h1 + h2) * sin(g) - cos(h1 - h2) * cos(h1 + h2 - g)) * length_;
}
// OURS: a 4 x 4 ordered pattern (the game reads a blue-noise picture)
float ordered(vec2 p) {
  vec2 q = mod(floor(p), 4.0);
  float x = q.x, y = q.y;
  float a = mod(x, 2.0), b = mod(y, 2.0), c = floor(x / 2.0), d = floor(y / 2.0);
  // Bayer's matrix: bit-reversed interleave of x ^ y and y
  float ab = abs(a - b), cd = abs(c - d);
  return (ab * 8.0 + b * 4.0 + cd * 2.0 + d + 0.5) / 16.0;
}
void main() {
  float depth = texture2D(depthMap, vUv).r;
  if (DEPTH_EMPTY(depth)) { gl_FragColor = vec4(1.0, 0.0, 0.0, 1.0); return; }
  vec3 P = viewAt(vUv);
  vec3 stored = texture2D(normalMap, vUv).rgb;
  vec3 n = stored * 2.0 - 1.0;
  // A piece without normals of its own: the surface's, from the depths round the pixel
  if (dot(n, n) < 0.25) n = cross(dFdx(P), dFdy(P));
  n = normalize(n);
  vec2 pixel = vUv * size;
  float turn = ordered(pixel), along = ordered(pixel.yx + vec2(1.0, 2.0));
  // The pixel's distance in the game's units
  float near = clamp(unit * inversesqrt(dot(P, P)), limits.x, limits.y);
  vec2 scale = vec2(2.0 * near * ((along - 0.5) * jitter + 1.0));
  float angle = turn * HALF_PI;
  float seen = (slice(P, n, vUv, angle, scale) + slice(P, n, vUv, angle + HALF_PI, scale)) * 0.25;
  gl_FragColor = vec4(clamp(seen, 0.0, 1.0), -P.z, 0.0, 1.0);
}`;

/**
 * A coarser picture of the occlusion over a finer one (Exact: multiplied; OURS: the average, over 4 x 4 of its pixels that
 * lie at about the same depth, which takes the noise's pattern out). `finest`: over the screen, the product to its power.
 */
export const joinLayers = (finest: boolean): string => /* glsl */ `
precision highp float;
varying vec2 vUv;
${DEPTH_GLSL}
uniform sampler2D coarse, ${finest ? 'depthMap' : 'fine'};
uniform vec2 coarseSize;
uniform float apart;   // how far apart two depths of one surface may lie, of the depth
${finest ? 'uniform mat4 inverseProjection;\nuniform float power;' : ''}
void main() {
  ${finest ? `float at = texture2D(depthMap, vUv).r;
  vec4 view = inverseProjection * vec4(vUv * 2.0 - 1.0, DEPTH_IN_CLIP(at), 1.0);
  vec2 own = vec2(1.0, DEPTH_EMPTY(at) ? 0.0 : - view.z / view.w);` : 'vec2 own = texture2D(fine, vUv).rg;'}
  float seen = 1.0;
  if (own.g > 0.0) {
    vec2 place = vUv * coarseSize - 0.5, mid = floor(place + 0.5);
    float sum = 0.0, weight = 0.0;
    for (int y = -2; y <= 2; y++) {
      for (int x = -2; x <= 2; x++) {
        vec2 there = mid + vec2(float(x), float(y));
        // How much of the pixel lies within the 4 x 4 round this place
        vec2 share = clamp(2.5 - abs(there - place), 0.0, 1.0);
        vec2 tap = texture2D(coarse, (there + 0.5) / coarseSize).rg;
        float w = share.x * share.y * (clamp(1.0 - abs(tap.g - own.g) / (apart * own.g), 0.0, 1.0) + 1e-4);
        sum += tap.r * w;
        weight += w;
      }
    }
    seen = own.r * sum / weight;
  }
  gl_FragColor = ${finest ? 'vec4(vec3(pow(max(seen, 0.0), power)), 1.0)' : 'vec4(seen, own.g, 0.0, 1.0)'};
}`;

/** What a lit material's fragment shader gains at its top. */
export const AO_FRAGMENT_TOP = /* glsl */ `
${PROBE_LIGHT}
// Two layers: the occlusion, and the light probes' light (one of a shader's 16 textures for both)
uniform highp sampler2DArray gameAoMap;
uniform vec2 gameAoTexel;
uniform vec3 gameAoLights;
#define GAME_AO
// What the lights take (a Forge block's shader puts its own baked occlusion in: the smaller of the two), and the screen's alone
float gameAoSeen = 1.0;
float gameAoScreen = 1.0;
// The occlusion in a surface's own grain (a rock's layers, gameRocks.ts)
float gameAoGrain = 1.0;
float gameAoLight = 0.0;
float gameAoHighlight = 0.0;
// What is left of a light that falls on the surface at this angle (EXACT, rock shader shbc 948808172 and the sun's 1980331037):
// the grain's occlusion, from it to the screen's by the light's share, and a shadow in the grain's hollows where the light comes in flat
float gameAoLeft( float share, vec3 normal, vec3 toward ) {
	float left = gameAoGrain + share * ( min( gameAoSeen, gameAoGrain ) - gameAoGrain );
	return left * clamp( 2.0 * gameAoGrain * gameAoGrain - 1.0 + clamp( dot( normal, toward ), 0.0, 1.0 ), 0.0, 1.0 );
}
`;

/** three.js's name for each lighting model's direct light, by the chunk that defines it. */
const DIRECT: [string, string][] = [
  ['#include <lights_physical_pars_fragment>', 'RE_Direct_Physical'], ['#include <lights_phong_pars_fragment>', 'RE_Direct_BlinnPhong'],
  ['#include <lights_lambert_pars_fragment>', 'RE_Direct_Lambert'], ['#include <lights_toon_pars_fragment>', 'RE_Direct_Toon'],
];

/**
 * What stands before a lit material's main(): three.js's light loops are left as they are (the stock ones, the
 * cascades', another patch's), and what they call is renamed. Each loop reads its light (getXLightInfo), which now also
 * sets that kind's share; each direct light (RE_Direct) is `direct`, with its diffuse taken by 1 + share x (ao - 1),
 * and the sun's highlight by the same (the other kinds' highlights are left as they are). A rock's grain takes from every
 * light besides (gameAoLeft; 1 everywhere else, which leaves the sum above).
 * A macro that names itself is not expanded again, so the first three still call three.js's functions.
 */
export const shares = (direct: string): string => /* glsl */ `
#define getDirectionalLightInfo( light, lit ) getDirectionalLightInfo( light, lit ); gameAoLight = gameAoLights.x; gameAoHighlight = gameAoLights.x
#define getSpotLightInfo( light, at, lit ) getSpotLightInfo( light, at, lit ); gameAoLight = gameAoLights.y; gameAoHighlight = 0.0
#define getPointLightInfo( light, at, lit ) getPointLightInfo( light, at, lit ); gameAoLight = gameAoLights.z; gameAoHighlight = 0.0
#undef RE_Direct
#define RE_Direct( lit, at, normal, view, coat, surface, reflected ) { vec3 gameAoBefore = reflected.directDiffuse, gameAoShine = reflected.directSpecular; ${direct}( lit, at, normal, view, coat, surface, reflected ); reflected.directDiffuse = gameAoBefore + ( reflected.directDiffuse - gameAoBefore ) * gameAoLeft( gameAoLight, normal, lit.direction ); reflected.directSpecular = gameAoShine + ( reflected.directSpecular - gameAoShine ) * gameAoLeft( gameAoHighlight, normal, lit.direction ); }
`;

/**
 * A lit material's fragment shader with the game's shares of the occlusion, whatever else has joined it and in
 * whatever order. Null when the shader has no lights, or has them already (it stays as it is).
 */
export function occludedFragment(fragment: string): string | null {
  const direct = DIRECT.find(([chunk]) => fragment.includes(chunk))?.[1];
  if (!direct || !fragment.includes('void main() {') || !fragment.includes('#include <aomap_fragment>') || fragment.includes('#define GAME_AO')) return null;
  return AO_FRAGMENT_TOP + fragment
    .replace('void main() {', `${shares(direct)}void main() {\n\tgameAoSeen = texture( gameAoMap, vec3( gl_FragCoord.xy * gameAoTexel, 0.0 ) ).r;\n\tgameAoScreen = gameAoSeen;\n\t${PROBES_SEEN}`)
    .replace('#include <aomap_fragment>', /* glsl */ `vec3 gameAoMirrored = reflectedLight.indirectSpecular;
#include <aomap_fragment>
	{
		// The game: ao = min(the material's own, the screen's, the grain's: shbc 975957751), on the sky's diffuse light whole
		float gameAoOwn = 1.0;
		#ifdef USE_AOMAP
			gameAoOwn = max( ambientOcclusion, 1e-4 );
		#endif
		float gameAoBoth = min( gameAoSeen, gameAoOwn ) / gameAoOwn;
		reflectedLight.indirectDiffuse *= min( gameAoBoth, gameAoGrain / gameAoOwn );
		#if defined( USE_ENVMAP ) && defined( STANDARD )
			float gameAoFacing = saturate( dot( geometryNormal, geometryViewDir ) );
			reflectedLight.indirectSpecular *= computeSpecularOcclusion( gameAoFacing, gameAoBoth, material.roughness );
			// With the map's light probes as the game's reflection pass has it (shbc 673807976): 0.8 of the screen's occlusion, none of the material's own
			if ( gameProbeLight.a >= 0.0 ) reflectedLight.indirectSpecular = gameAoMirrored * computeSpecularOcclusion( gameAoFacing, 1.0 + 0.8 * ( gameAoScreen - 1.0 ), min( material.roughness, 0.99 ) );
		#endif
	}`);
}

/** Whether a drawn thing is a solid piece: one the game's lighting passes shade (it writes depth, nothing shows through it). */
export function solidPiece(part: Object3D): boolean {
  const mesh = part as Mesh;
  if (!mesh.isMesh) return false;
  const materials = Array.isArray(mesh.material) ? mesh.material : [mesh.material];
  return materials.length > 0 && materials.every(m => !m.transparent && !(m as { isShaderMaterial?: boolean }).isShaderMaterial && m.alphaTest === 0 && m.depthWrite && m.visible);
}

/** Who else goes on from the depth drawn here: `take` is called once it has every solid piece but the ones `left`, which are drawn after. */
export interface SharedAoDepth { left: ReadonlySet<Object3D>, take(): void }
/** How three.js draws a piece, each with a shader of its own: 0 alone, 1 many in one go, 2 by bones. */
const kindOf = (piece: Mesh & { isInstancedMesh?: boolean, isSkinnedMesh?: boolean }): number => (piece.isSkinnedMesh ? 2 : Number(!!piece.isInstancedMesh));

/** What a lit material reads where there is no occlusion, there are no light probes and nothing is mirrored on the screen: the layers of one texel. */
export function unshadedLayers(THREE: Three) {
  const layers = new THREE.DataArrayTexture(new Float32Array([1, 1, 1, 1, 0, 0, 0, -1, 0, 0, 0, 0]), 1, 1, 3);
  layers.type = THREE.FloatType;
  layers.needsUpdate = true;
  return layers;
}

/**
 * The game's contact shading for a scene drawn by `renderer`: call `draw(scene, camera)` each frame before the scene is
 * drawn. It draws the solid pieces' depth and normals, works their occlusion out, and makes every lit solid material in
 * the scene read it (a material that comes later too: each is joined once, after its own shader).
 */
export function gameAo(THREE: Three, renderer: AoRenderer, tunables: AoTunables = AO_TUNABLES) {
  const depth = new THREE.DepthTexture(1, 1, THREE.FloatType);
  const pieces = new THREE.WebGLRenderTarget(1, 1, { depthTexture: depth, minFilter: THREE.NearestFilter, magFilter: THREE.NearestFilter });
  const picture = () => new THREE.WebGLRenderTarget(1, 1, { type: THREE.HalfFloatType, format: THREE.RGBAFormat, minFilter: THREE.NearestFilter, magFilter: THREE.NearestFilter, depthBuffer: false });
  // Its layers: the occlusion, the light probes' light, and what is mirrored on the screen
  const shaded = new THREE.WebGLArrayRenderTarget(1, 1, 3, { type: THREE.HalfFloatType, format: THREE.RGBAFormat, minFilter: THREE.NearestFilter, magFilter: THREE.NearestFilter, depthBuffer: false });
  const dark = new THREE.ShaderMaterial({ vertexShader: VERTEX, fragmentShader: 'void main() { gl_FragColor = vec4( 0.0, 0.0, 0.0, - 1.0 ); }', depthTest: false, depthWrite: false });
  /** The map's light probes, once they are loaded. */
  let probes: GameProbes | null = null;
  /** What is mirrored on the screen, where it is looked for. */
  let mirrors: GameScreenMirrors | null = null;
  /** Whether the layer the materials read says that there are no probes, at its size of now. */
  let blank = false;
  // Pieces drawn alone, many in one go and by bones each have a material: three.js works a shared one's shader out again
  // whenever a piece of another kind follows (some 40 times a frame, a fifth of this pass). So have those seen from their
  // front alone: their backs leave no depth
  const normals = Array.from({ length: 6 }, (_, kind) => new THREE.MeshNormalMaterial({ side: kind < 3 ? THREE.DoubleSide : THREE.FrontSide }));
  // Square to the surface, as three.js turns them. MEASURED: not as the lit materials turn theirs (gameNormals.ts), which
  // lean on a stretched piece. The court's cyan lines are drawn out 35 times and more, and each of their ribs lay in a dark
  // of its own; 20 of the game's pictures are met better so (a mean error of 3.05 of 255, 3.16 with the others)
  const kinds: Mesh[][] = normals.map(() => []);
  /** What `share` leaves out, drawn after the rest. */
  const late: Mesh[][] = normals.map(() => []);
  let left: ReadonlySet<Object3D> | null = null;
  /** The rocks, by their relief: each has a material that draws it. */
  const reliefs = new Map<RockRelief, { material: Material, rocks: Mesh[] }>();
  const rocksOf = (relief: RockRelief): Mesh[] => {
    const found = reliefs.get(relief) ?? { material: reliefNormals(THREE, relief), rocks: [] };
    reliefs.set(relief, found);
    return found.rocks;
  };
  /** The shapes drawn in their parts' place (gameWhole.ts), and the layers they are on: no camera sees them otherwise. */
  const inPlace = new Map<Mesh, number>();
  const list = new THREE.Scene();
  list.matrixWorldAutoUpdate = false;
  const inverseProjection = { value: new THREE.Matrix4() };
  const pass = (fragmentShader: string, given: Record<string, { value: unknown }>) => new THREE.ShaderMaterial({ vertexShader: VERTEX, fragmentShader, depthTest: false, depthWrite: false, uniforms: given });
  /** Finest first: a layer's occlusion alone, and with the coarser ones multiplied in (the coarsest has none). */
  const layers = Array.from({ length: AO_LAYERS }, (_, layer) => {
    const alone = picture(), size = { value: new THREE.Vector2(1, 1) };
    return {
      alone, joined: layer < AO_LAYERS - 1 ? picture() : alone, size,
      occlusion: pass(OCCLUSION, {
        depthMap: { value: depth }, normalMap: { value: pieces.texture }, inverseProjection, size,
        steps: { value: new THREE.Vector2(stepOnScreen(tunables.steps[0], layer, tunables), stepOnScreen(tunables.steps[1], layer, tunables)) },
        falloff: { value: new THREE.Vector2(tunables.outerWorldRadius, 1 / (tunables.outerWorldRadius - tunables.innerWorldRadius)) },
        limits: { value: new THREE.Vector2(1 / tunables.minStepWorldDistance, 1 / tunables.maxStepWorldDistance) },
        depths: { value: new THREE.Vector2(tunables.minRadiusWorldDistance * GAME_UNIT, tunables.maxRadiusWorldDistance * GAME_UNIT) },
        jitter: { value: tunables.strideNoiseIntensity }, unit: { value: GAME_UNIT },
      }),
    };
  });
  /** Each layer but the coarsest with the next coarser one over it, coarsest first; then the finest over the screen. */
  const joins = layers.slice(0, -1).map((fine, i) => ({
    target: fine.joined,
    material: pass(joinLayers(false), { coarse: { value: layers[i + 1].joined.texture }, fine: { value: fine.alone.texture }, coarseSize: layers[i + 1].size, apart: { value: AO_APART * layerPixels(i + 1) } }),
  })).reverse();
  const whole = pass(joinLayers(true), {
    coarse: { value: layers[0].joined.texture }, depthMap: { value: depth }, inverseProjection, coarseSize: layers[0].size, apart: { value: AO_APART * layerPixels(0) }, power: { value: AO_POWER },
  });
  const quad = new THREE.Mesh<InstanceType<Three['PlaneGeometry']>, Material>(new THREE.PlaneGeometry(2, 2), whole);
  quad.frustumCulled = false;
  const screen = new THREE.Scene();
  screen.name = 'game-ao';
  screen.add(quad);
  const flat = flatCamera(THREE);
  /** What the lit materials read: the occlusion's picture, one pixel of it, the lights' shares. */
  const uniforms = {
    gameAoMap: { value: shaded.texture as unknown },
    gameAoTexel: { value: new THREE.Vector2(1, 1) },
    gameAoLights: { value: new THREE.Vector3(AO_LIGHTS.sun, AO_LIGHTS.spot, AO_LIGHTS.omni) },
  };
  const ready = new WeakSet<Material>();
  /** Draws a material over the whole of a target, or of one of its layers. */
  const over = (material: Material, target: unknown, layer?: number) => {
    quad.material = material;
    renderer.setRenderTarget(target, layer);
    renderer.render(screen, flat);
  };
  const canvasSize = new THREE.Vector2();
  const unseen: { part: Object3D, mask: number }[] = [];

  const join = (material: Material) => {
    ready.add(material);
    // Named in the material's program cache key: the occlusion's picture is a sampler, and a material that is not
    // joined must never draw with a joined one's program (nor the other way around)
    joinShader(material, AO_PATCH, shader => {
      const lit = shader as unknown as Shader;
      const fragment = occludedFragment(lit.fragmentShader);
      // Joined before, for a scene's occlusion that is gone: this one's picture in its place
      Object.assign(lit.uniforms, uniforms);
      if (fragment) lit.fragmentShader = fragment;
    });
  };

  /** What the pass does not see takes the light probes' light by itself. */
  const joinUnseen = (part: Mesh) => {
    if (probes && part.isMesh) probes.join(part);
  };

  /** Joins what is drawn under `root`: a solid piece's materials here, the rest to the probes. Whether it is a solid piece. */
  const joinPart = (part: Mesh): boolean => {
    if (!solidPiece(part)) {
      joinUnseen(part);
      return false;
    }
    for (const material of Array.isArray(part.material) ? part.material : [part.material]) if (!ready.has(material)) join(material);
    // A mountain past the far plane would be cut off in this pass: it had the whole sky's light, as if nothing stood there
    if (isFarPiece(part)) joinUnseen(part);
    return true;
  };

  /** Every picture as big as what is drawn. */
  const fit = (width: number, height: number) => {
    if (pieces.width === width && pieces.height === height) return;
    pieces.setSize(width, height);
    shaded.setSize(width, height, 3);
    for (const [i, layer] of layers.entries()) {
      layer.size.value.set(Math.ceil(width / layerPixels(i)), Math.ceil(height / layerPixels(i)));
      for (const target of new Set([layer.alone, layer.joined])) target.setSize(layer.size.value.x, layer.size.value.y);
    }
    blank = false;
    uniforms.gameAoTexel.value.set(1 / width, 1 / height);
  };

  /** Draws the listed pieces, each kind with its material and each picture's rocks with theirs. */
  const drawPieces = (camera: Camera, share?: SharedAoDepth) => {
    const drawAll = (all: Mesh[], material: Material) => {
      // Their own places in the scene are left as they are: only listed here
      list.children = all;
      list.overrideMaterial = material;
      renderer.render(list, camera);
    };
    // (with nothing solid in the view the picture is drawn all the same, empty)
    const none = kinds.every(kind => kind.length === 0);
    kinds.forEach((kind, index) => {
      if (kind.length > 0 || (none && index === 0)) drawAll(kind, normals[index]);
    });
    for (const { material, rocks } of reliefs.values()) if (rocks.length > 0) drawAll(rocks, material);
    if (!share) return;
    share.take();
    renderer.setRenderTarget(pieces);
    late.forEach((kind, index) => { if (kind.length > 0) drawAll(kind, normals[index]); });
  };

  /** Lists a solid piece with the others of its kind, or a rock with those of its picture, to be drawn for the pass; the rest it hides from the pass's camera. */
  const listPiece = (part: Object3D) => {
    const drawn = part as Mesh & { isLine?: boolean, isPoints?: boolean, isSprite?: boolean };
    if (!drawn.isMesh && !drawn.isLine && !drawn.isPoints && !drawn.isSprite) return;
    if (!joinPart(drawn)) {
      unseen.push({ part, mask: part.layers.mask });
      part.layers.mask = 0;
      return;
    }
    const { side } = [drawn.material].flat()[0], kind = kindOf(drawn) + (side === THREE.FrontSide ? 3 : 0);
    // A shell seen from behind (the team's outline) stands round its piece: the piece is what is drawn here
    if (side === THREE.BackSide) return;
    // OURS: a mountain that reaches past the far plane has no occlusion, or its nearer slope would lie darker, up to an edge
    if (isFarPiece(part)) return;
    if (left?.has(drawn)) {
      late[kind].push(drawn);
      return;
    }
    const relief = reliefOf(drawn.material);
    if (relief) {
      rocksOf(relief).push(drawn);
      return;
    }
    const shape = shapeOf(drawn);
    if (shape && inPlace.has(shape)) return;
    if (shape) inPlace.set(shape, shape.layers.mask);
    kinds[kind].push(shape ?? drawn);
  };

  return {
    uniforms,
    /** Joins all there is under `root` now, seen or not, but `left` (the waters, never drawn for this): its shaders can then be made before it is drawn. */
    join(root: Object3D, left?: ReadonlySet<Object3D>) {
      root.traverse(part => { if (!left?.has(part)) joinPart(part as Mesh); });
    },
    /** The solid pieces' depth as last drawn, as big as the canvas (the water reads what lies under it there: gameWater.ts). */
    depth,
    /** The occlusion of what `camera` sees of `scene`, ready for the scene's own drawing: over the canvas, or a picture of `side` pixels a side. */
    draw(scene: Object3D, camera: Camera, side?: number, share?: SharedAoDepth) {
      if (side === undefined) renderer.getDrawingBufferSize(canvasSize);
      else canvasSize.set(side, side);
      const width = Math.max(1, canvasSize.x), height = Math.max(1, canvasSize.y);
      fit(width, height);
      // Only the solid pieces are drawn for it (the rest keep their place in the scene, unseen by this camera's pass),
      // and each lit solid material is joined
      unseen.length = 0;
      for (const kind of [...kinds, ...late]) kind.length = 0;
      left = share?.left ?? null;
      for (const { rocks } of reliefs.values()) rocks.length = 0;
      scene.traverseVisible(listPiece);
      const before = renderer.getRenderTarget(), clearing = renderer.autoClear, shadows = renderer.shadowMap?.autoUpdate;
      try {
        // The sun's shadow maps are drawn with the scene itself, once
        if (renderer.shadowMap) renderer.shadowMap.autoUpdate = false;
        renderer.setRenderTarget(pieces);
        renderer.clear?.();
        renderer.autoClear = false;
        for (const shape of inPlace.keys()) shape.layers.mask |= camera.layers.mask;
        drawPieces(camera, share);
      } finally {
        list.children = [];
        for (const [shape, mask] of inPlace) shape.layers.mask = mask;
        inPlace.clear();
        renderer.autoClear = clearing;
        if (renderer.shadowMap) renderer.shadowMap.autoUpdate = shadows;
        for (const { part, mask } of unseen) part.layers.mask = mask;
        unseen.length = 0;
      }
      inverseProjection.value.copy(camera.projectionMatrixInverse);
      for (const layer of layers) over(layer.occlusion, layer.alone);
      for (const { material, target } of joins) over(material, target);
      over(whole, shaded, 0);
      if (probes) probes.draw({ depth, normals: pieces.texture, width, height, camera, screen: over, target: shaded, layer: 1 });
      else if (!blank) over(dark, shaded, 1);
      blank = !probes;
      const pass = { depth, normals: pieces.texture, width, height, camera, screen: over, target: shaded, layer: 2 };
      if (side === undefined) mirrors?.draw(pass);
      else mirrors?.leave(pass);
      renderer.setRenderTarget(before);
    },
    /** What is mirrored on the screen is worked out from now on, from the same pictures. */
    mirror(given: GameScreenMirrors) {
      mirrors = given;
    },
    /** Whether the map's light probes light the pieces. */
    lit: () => probes !== null,
    /** The map's light probes from now on (their pass runs with the occlusion's, from the same pictures); null takes them away. */
    light(given: GameProbes | null) {
      probes = given;
    },
    /** Frees the passes; the materials joined to them are lit whole again. */
    dispose() {
      uniforms.gameAoMap.value = unshadedLayers(THREE);
      for (const target of [pieces, shaded, ...layers.flatMap(({ alone, joined }) => [alone, joined])]) target.dispose();
      depth.dispose();
      for (const material of [...normals, ...[...reliefs.values()].map(relief => relief.material), whole, dark, ...layers.map(layer => layer.occlusion), ...joins.map(join => join.material)]) material.dispose();
      probes?.dispose();
      mirrors?.dispose();
      quad.geometry.dispose();
    },
  };
}

export type GameAo = ReturnType<typeof gameAo>;
