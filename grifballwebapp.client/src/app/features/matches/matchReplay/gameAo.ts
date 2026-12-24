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
 *   1 + (noise - 0.5) x the row's noise strength.
 *
 * INFERRED:
 * - the two steps of the row (`AO_INFERRED`): how FirstStep 50, SecondStep 100 and StrideMultiplier 0.03 make them was
 *   not followed in the CPU's code: taken as step x multiplier, in the picture's heights, the same length across as
 *   up; and the row's noise strength as StrideNoiseIntensity 1. Whether a quality setting replaces the defaults per
 *   view was not followed either;
 * - the intensity makes the screen's ao 1 + 0.75 (v - 1): the pass that applies it is not among the shaders read, and
 *   the three other numbers of the same tag block are used that way;
 * - the spot and point lights' share on their specular light, and the "specular occlusion" of the reflections: not
 *   followed in the game's shaders. Here those lights' specular is left alone and the reflections take three.js's own
 *   specular occlusion.
 *
 * OURS, not the game's: the noise is a 4 x 4 ordered pattern, not the game's blue-noise picture; one 4 x 4 depth-aware
 * blur stands for the game's blur and its filter over time; the game's hierarchy of resolutions is one resolution; the
 * normals are the pieces' own (no normal maps); see-through and cut-out pieces neither shade nor are shaded (the
 * game's are drawn after its lighting too).
 */
import { PROBE_LIGHT } from './gameAmbient';
import { GameProbes } from './gameProbes';
import { joinShader } from './shaderPatch';

type Three = typeof import('three');
type Material = InstanceType<Three['Material']>;
type Object3D = InstanceType<Three['Object3D']>;
type Mesh = InstanceType<Three['Mesh']>;
type Camera = InstanceType<Three['PerspectiveCamera']>;
type Shader = { uniforms: Record<string, { value: unknown }>, vertexShader: string, fragmentShader: string };

/** Exact: the level's GTAO intensity (see the top for how it is applied). */
export const AO_INTENSITY = 0.75;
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
/** INFERRED (see the top): a step on screen is 2 x clamp(1 / |P|, ..) x step x multiplier of the picture's height. */
export const AO_INFERRED = { stepOnScreen: (step: number, tunables: AoTunables = AO_TUNABLES): number => step * tunables.strideMultiplier };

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

/** The game's occlusion of a pixel (see the top): r the visibility, g the depth (for the blur). */
export const OCCLUSION = /* glsl */ `
precision highp float;
varying vec2 vUv;
uniform sampler2D depthMap, normalMap;
uniform mat4 inverseProjection;
uniform vec2 size;      // of the picture, in pixels
uniform vec2 stride;    // one step of the row, in the picture's widths and heights
uniform vec2 steps, falloff, limits, depths;
uniform float jitter, unit;
const float HALF_PI = 1.57079637, PI = 3.14159274;
vec3 viewAt(vec2 uv) {
  vec4 v = inverseProjection * vec4(uv * 2.0 - 1.0, texture2D(depthMap, uv).r * 2.0 - 1.0, 1.0);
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
  if (depth >= 1.0) { gl_FragColor = vec4(1.0, 0.0, 0.0, 1.0); return; }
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
  vec2 scale = stride * 2.0 * near * ((along - 0.5) * jitter + 1.0);
  float angle = turn * HALF_PI;
  float seen = (slice(P, n, vUv, angle, scale) + slice(P, n, vUv, angle + HALF_PI, scale)) * 0.25;
  gl_FragColor = vec4(clamp(seen, 0.0, 1.0), -P.z, 0.0, 1.0);
}`;

/** OURS: the 4 x 4 blur that keeps to its own depth, then the game's intensity (see the top). */
export const BLUR = /* glsl */ `
precision highp float;
varying vec2 vUv;
uniform sampler2D occlusion;
uniform vec2 texel;
uniform float intensity;
void main() {
  vec2 mid = texture2D(occlusion, vUv).rg;
  float sum = 0.0, weight = 0.0;
  for (int y = -2; y < 2; y++) {
    for (int x = -2; x < 2; x++) {
      vec2 tap = texture2D(occlusion, vUv + vec2(float(x), float(y)) * texel).rg;
      float w = mid.g <= 0.0 ? 1.0 : clamp(1.0 - abs(tap.g - mid.g) / (0.02 * mid.g), 0.0, 1.0) + 1e-4;
      sum += tap.r * w;
      weight += w;
    }
  }
  float seen = mid.g <= 0.0 ? 1.0 : sum / weight;
  gl_FragColor = vec4(vec3(1.0 + intensity * (seen - 1.0)), 1.0);
}`;

/** What a lit material's fragment shader gains at its top. */
export const AO_FRAGMENT_TOP = /* glsl */ `
${PROBE_LIGHT}
// Two layers: the occlusion, and the light probes' light (one of a shader's 16 textures for both)
uniform highp sampler2DArray gameAoMap;
uniform vec2 gameAoTexel;
uniform vec3 gameAoLights;
float gameAoSeen = 1.0;
float gameAoLight = 0.0;
float gameAoHighlight = 0.0;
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
 * and the sun's highlight by the same (the other kinds' highlights are left as they are).
 * A macro that names itself is not expanded again, so the first three still call three.js's functions.
 */
export const shares = (direct: string): string => /* glsl */ `
#define getDirectionalLightInfo( light, lit ) getDirectionalLightInfo( light, lit ); gameAoLight = gameAoLights.x; gameAoHighlight = gameAoLights.x
#define getSpotLightInfo( light, at, lit ) getSpotLightInfo( light, at, lit ); gameAoLight = gameAoLights.y; gameAoHighlight = 0.0
#define getPointLightInfo( light, at, lit ) getPointLightInfo( light, at, lit ); gameAoLight = gameAoLights.z; gameAoHighlight = 0.0
#undef RE_Direct
#define RE_Direct( lit, at, normal, view, coat, surface, reflected ) { vec3 gameAoBefore = reflected.directDiffuse, gameAoShine = reflected.directSpecular; ${direct}( lit, at, normal, view, coat, surface, reflected ); reflected.directDiffuse = gameAoBefore + ( reflected.directDiffuse - gameAoBefore ) * ( 1.0 + gameAoLight * ( gameAoSeen - 1.0 ) ); reflected.directSpecular = gameAoShine + ( reflected.directSpecular - gameAoShine ) * ( 1.0 + gameAoHighlight * ( gameAoSeen - 1.0 ) ); }
`;

/**
 * A lit material's fragment shader with the game's shares of the occlusion, whatever else has joined it and in
 * whatever order. Null when the shader has no lights, or has them already (it stays as it is).
 */
export function occludedFragment(fragment: string): string | null {
  const direct = DIRECT.find(([chunk]) => fragment.includes(chunk))?.[1];
  if (!direct || !fragment.includes('void main() {') || !fragment.includes('#include <aomap_fragment>') || fragment.includes('gameAoMap')) return null;
  return AO_FRAGMENT_TOP + fragment
    .replace('void main() {', `${shares(direct)}void main() {\n\tgameAoSeen = texture( gameAoMap, vec3( gl_FragCoord.xy * gameAoTexel, 0.0 ) ).r;\n\tgameProbeLight = texture( gameAoMap, vec3( gl_FragCoord.xy * gameAoTexel, 1.0 ) );`)
    .replace('#include <aomap_fragment>', /* glsl */ `#include <aomap_fragment>
	{
		// The game: ao = min(the material's own, the screen's), on the sky's diffuse light whole
		float gameAoOwn = 1.0;
		#ifdef USE_AOMAP
			gameAoOwn = max( ambientOcclusion, 1e-4 );
		#endif
		float gameAoBoth = min( gameAoSeen, gameAoOwn ) / gameAoOwn;
		reflectedLight.indirectDiffuse *= gameAoBoth;
		#if defined( USE_ENVMAP ) && defined( STANDARD )
			reflectedLight.indirectSpecular *= computeSpecularOcclusion( saturate( dot( geometryNormal, geometryViewDir ) ), gameAoBoth, material.roughness );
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

/** How three.js draws a piece, each with a shader of its own: 0 alone, 1 many in one go, 2 by bones. */
const kindOf = (piece: Mesh & { isInstancedMesh?: boolean, isSkinnedMesh?: boolean }): number => (piece.isSkinnedMesh ? 2 : Number(!!piece.isInstancedMesh));

/** What a lit material reads where there is no occlusion and there are no light probes: both layers of one texel. */
export function unshadedLayers(THREE: Three) {
  const layers = new THREE.DataArrayTexture(new Float32Array([1, 1, 1, 1, 0, 0, 0, -1]), 1, 1, 2);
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
  const depth = new THREE.DepthTexture(1, 1);
  const pieces = new THREE.WebGLRenderTarget(1, 1, { depthTexture: depth, minFilter: THREE.NearestFilter, magFilter: THREE.NearestFilter });
  const raw = new THREE.WebGLRenderTarget(1, 1, { type: THREE.HalfFloatType, format: THREE.RGBAFormat, minFilter: THREE.NearestFilter, magFilter: THREE.NearestFilter, depthBuffer: false });
  // Its layers: the occlusion, and the light probes' light
  const shaded = new THREE.WebGLArrayRenderTarget(1, 1, 2, { type: THREE.HalfFloatType, format: THREE.RGBAFormat, minFilter: THREE.NearestFilter, magFilter: THREE.NearestFilter, depthBuffer: false });
  const dark = new THREE.ShaderMaterial({ vertexShader: VERTEX, fragmentShader: 'void main() { gl_FragColor = vec4( 0.0, 0.0, 0.0, - 1.0 ); }', depthTest: false, depthWrite: false });
  /** The map's light probes, once they are loaded. */
  let probes: GameProbes | null = null;
  /** Whether the layer the materials read says that there are no probes, at its size of now. */
  let blank = false;
  // Pieces drawn alone, many in one go and by bones each have a material: three.js works a shared one's shader out again
  // whenever a piece of another kind follows (some 40 times a frame, a fifth of this pass)
  const normals = Array.from({ length: 3 }, () => new THREE.MeshNormalMaterial({ side: THREE.DoubleSide }));
  const kinds: Mesh[][] = normals.map(() => []);
  const list = new THREE.Scene();
  list.matrixWorldAutoUpdate = false;
  const occlusion = new THREE.ShaderMaterial({
    vertexShader: VERTEX, fragmentShader: OCCLUSION, depthTest: false, depthWrite: false,
    uniforms: {
      depthMap: { value: depth }, normalMap: { value: pieces.texture }, inverseProjection: { value: new THREE.Matrix4() },
      size: { value: new THREE.Vector2(1, 1) }, stride: { value: new THREE.Vector2(1, 1) },
      steps: { value: new THREE.Vector2(AO_INFERRED.stepOnScreen(tunables.steps[0], tunables), AO_INFERRED.stepOnScreen(tunables.steps[1], tunables)) },
      falloff: { value: new THREE.Vector2(tunables.outerWorldRadius, 1 / (tunables.outerWorldRadius - tunables.innerWorldRadius)) },
      limits: { value: new THREE.Vector2(1 / tunables.minStepWorldDistance, 1 / tunables.maxStepWorldDistance) },
      depths: { value: new THREE.Vector2(tunables.minRadiusWorldDistance * GAME_UNIT, tunables.maxRadiusWorldDistance * GAME_UNIT) },
      jitter: { value: tunables.strideNoiseIntensity }, unit: { value: GAME_UNIT },
    },
  });
  const blur = new THREE.ShaderMaterial({
    vertexShader: VERTEX, fragmentShader: BLUR, depthTest: false, depthWrite: false,
    uniforms: { occlusion: { value: raw.texture }, texel: { value: new THREE.Vector2(1, 1) }, intensity: { value: AO_INTENSITY } },
  });
  const quad = new THREE.Mesh<InstanceType<Three['PlaneGeometry']>, Material>(new THREE.PlaneGeometry(2, 2), occlusion);
  quad.frustumCulled = false;
  const screen = new THREE.Scene();
  screen.name = 'game-ao';
  screen.add(quad);
  const flat = new THREE.Camera();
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
    return true;
  };

  return {
    uniforms,
    /** Joins all there is under `root` now, seen or not: its shaders can then be made before it is drawn. */
    join(root: Object3D) {
      root.traverse(part => { joinPart(part as Mesh); });
    },
    /** The solid pieces' depth as last drawn, as big as the canvas (the water reads what lies under it there: gameWater.ts). */
    depth,
    /** The occlusion of what `camera` sees of `scene`, ready for the scene's own drawing. */
    draw(scene: Object3D, camera: Camera) {
      renderer.getDrawingBufferSize(canvasSize);
      const width = Math.max(1, canvasSize.x), height = Math.max(1, canvasSize.y);
      if (pieces.width !== width || pieces.height !== height) {
        for (const target of [pieces, raw]) target.setSize(width, height);
        shaded.setSize(width, height, 2);
        blank = false;
        uniforms.gameAoTexel.value.set(1 / width, 1 / height);
        blur.uniforms['texel'].value.set(1 / width, 1 / height);
        occlusion.uniforms['size'].value.set(width, height);
        // The same length across as up
        occlusion.uniforms['stride'].value.set(height / width, 1);
      }
      // Only the solid pieces are drawn for it (the rest keep their place in the scene, unseen by this camera's pass),
      // and each lit solid material is joined
      unseen.length = 0;
      for (const kind of kinds) kind.length = 0;
      scene.traverseVisible(part => {
        const drawn = part as Mesh & { isLine?: boolean, isPoints?: boolean, isSprite?: boolean };
        if (!drawn.isMesh && !drawn.isLine && !drawn.isPoints && !drawn.isSprite) return;
        if (!joinPart(drawn)) {
          unseen.push({ part, mask: part.layers.mask });
          part.layers.mask = 0;
          return;
        }
        kinds[kindOf(drawn)].push(drawn);
      });
      const before = renderer.getRenderTarget(), clearing = renderer.autoClear, shadows = renderer.shadowMap?.autoUpdate;
      try {
        // The sun's shadow maps are drawn with the scene itself, once
        if (renderer.shadowMap) renderer.shadowMap.autoUpdate = false;
        renderer.setRenderTarget(pieces);
        renderer.clear?.();
        renderer.autoClear = false;
        kinds.forEach((kind, index) => {
          if (index > 0 && kind.length === 0) return;
          // Their own places in the scene are left as they are: only listed here
          list.children = kind;
          list.overrideMaterial = normals[index];
          renderer.render(list, camera);
        });
      } finally {
        list.children = [];
        renderer.autoClear = clearing;
        if (renderer.shadowMap) renderer.shadowMap.autoUpdate = shadows;
        for (const { part, mask } of unseen) part.layers.mask = mask;
        unseen.length = 0;
      }
      occlusion.uniforms['inverseProjection'].value.copy(camera.projectionMatrixInverse);
      over(occlusion, raw);
      over(blur, shaded, 0);
      if (probes) probes.draw({ depth, normals: pieces.texture, width, height, camera, screen: over, target: shaded, layer: 1 });
      else if (!blank) over(dark, shaded, 1);
      blank = !probes;
      renderer.setRenderTarget(before);
    },
    /** The map's light probes from now on (their pass runs with the occlusion's, from the same pictures); null takes them away. */
    light(given: GameProbes | null) {
      probes = given;
    },
    /** Frees the passes; the materials joined to them are lit whole again. */
    dispose() {
      uniforms.gameAoMap.value = unshadedLayers(THREE);
      for (const target of [pieces, raw, shaded]) target.dispose();
      depth.dispose();
      for (const material of [...normals, occlusion, blur, dark]) material.dispose();
      probes?.dispose();
      quad.geometry.dispose();
    },
  };
}

export type GameAo = ReturnType<typeof gameAo>;
