/**
 * Halo Infinite's auto exposure, for the real court in the game's display pass (gameDisplay.ts): how bright the light in
 * view is, and the camera's exposure easing to it. Sigma Stadium lies on the range's minimum (-1 stop) from most places
 * and up to 0.8 stops above it where the view is mostly shade.
 *
 * Exact, exe 6.10026.19225.0:
 * - what is measured is not the picture but the light on it (g_LightingOnlyTexture; Lum the Rec.709 weights of a 2.2
 *   display): Lum(the sky's and the bounced light x occlusion x (1 - F)), the same light with the surface's color, x
 *   the exposure once more (the sun's pass adds what is already drawn), and Lum(the sun's and the lights' light without
 *   the surface's color, as the sun's pass turns it back (METER_DIRECT) + their highlights); a sky pixel is 4 x Lum(its
 *   color). The fog is not in it. All x the exposure;
 * - a pane lays its own light over that by its opacity, and so does a hard light or a particle (gameMeterPanes.ts);
 * - a rock's grain (gameAo.ts, gameAoGrain) and the occlusion take from it as from the picture;
 * - the water's shader (shbc -1053425405) writes four pictures, and the measured light is not one of them: the light on
 *   what lies under it stays;
 * - it is measured in 11 x 7 tiles (compute shaders 1048056819, -2052556168): each tile's median light (the mean of its
 *   40th, 50th and 60th percentiles, in 64 steps of 0 to 4), then half the logarithm of the tiles' mean and half the
 *   mean of their logarithms, the picture's edges counting less (bitmap 2046369); the exposure wanted is what brings
 *   that to 2^-0.5;
 * - the camera's exposure (0x140596ca8) eases to it, within the level's range, 1.5 x the difference a second and at
 *   most 0.1 stops a frame, and only while every target of the last 0.1 s lies on one side of it; a frame that is told
 *   to adapt at once goes nine tenths of the way.
 *
 * INFERRED: that no later pass adds to it where the water is. A light's highlight is three.js's here.
 * Not known, so not in it: whether a glowing surface adds its glow.
 * Ours: 256 pixels a tile stand for the game's every second pixel; what counts as a jump of the camera (JUMP_METERS,
 * JUMP_DEGREES), after which the exposure is told to adapt at once; the measured light comes back a frame or more later
 * (never waited for), as the game's own does.
 */
import { flatCamera } from './gameDepth';
import { covers, meterPanes, PaneRenderer } from './gameMeterPanes';
import { readBack } from './gameReadBack';
import { DRAWN_AS, joinShader } from './shaderPatch';

type Three = typeof import('three');
type Material = InstanceType<Three['Material']>;
type Mesh = InstanceType<Three['Mesh']>;
type Object3D = InstanceType<Three['Object3D']>;
type Camera = InstanceType<Three['Camera']>;

/**
 * Whether the court's exposure is measured; off, it is the fixed -1 stop. MEASURED on 20 of the game's own pictures: their
 * whole light is met within 5% in 17, and 6 to 17% low in the three that look through the most glass. In a replay it stays
 * within 0.02 stops while the camera stands or the clock is dragged.
 */
export const GAME_METER: boolean = true;

/** Exact: the tiles, the histogram's steps and the light they reach to, the percentiles, the tiles' weights (of 255). */
export const METER_TILES = [11, 7] as const;
export const METER_BINS = 64;
export const METER_REACH = 4;
export const METER_PERCENTILES = [0.4, 0.5, 0.6] as const;
export const METER_WEIGHTS = { corner: 30, row: 123, column: 59, inside: 255 } as const;
/** Exact: half between the logarithm of the mean and the mean of the logarithms (the dws's sensitivity); the level aimed at, in stops. */
export const METER_SENSITIVITY = 0.5;
export const METER_AIM_EV = -0.5;
/** Exact: the easing, of the level's dws. */
export const METER_SPEED = 1.5;
export const METER_STEP_EV = 0.1;
export const METER_STEADY_SECONDS = 0.1;
/** Ours: the light is measured again after so long, once a jump has settled: the exposure eases over far more, and a reading holds the page up for a millisecond or two. */
export const METER_EVERY_SECONDS = 0.1;
/** Exact: the share of the way a frame told to adapt at once goes. */
export const METER_INSTANT = 0.9;
/** Exact: the weights of a color's brightness, and the sky's share in the measured light. */
export const METER_LUMINANCE = [0.3086, 0.6094, 0.082] as const;
export const METER_SKY = 4;

/** Ours: a camera that moved or turned this much from one frame to the next has jumped. */
export const JUMP_METERS = 5;
export const JUMP_DEGREES = 25;
/** Ours: 16 x 16 pixels a tile, four to a pixel of the picture read back. */
const SAMPLES = 16;
export const METER_SIZE = [METER_TILES[0] * SAMPLES / 2, METER_TILES[1] * SAMPLES / 2] as const;
/** Ours: a jump has settled when the exposure is this near the target, or after so many readings. */
const SETTLED_EV = 0.02;
const SETTLING_READINGS = 6;

const tileWeight = (x: number, y: number): number => {
  const side = x === 0 || x === METER_TILES[0] - 1, end = y === 0 || y === METER_TILES[1] - 1;
  if (side && end) return METER_WEIGHTS.corner / 255;
  if (end) return METER_WEIGHTS.row / 255;
  return (side ? METER_WEIGHTS.column : METER_WEIGHTS.inside) / 255;
};

/** The step a share of a tile's pixels lies under: the step's number and how far into its own pixels the share ends. */
const percentile = (histogram: Uint32Array, count: number, share: number): number => {
  let left = Math.floor(count * share), step = 0;
  while (step < METER_BINS - 1 && left >= histogram[step]) left -= histogram[step++];
  return step + left / Math.max(histogram[step], 1);
};

/** Each tile's median light, a row after another, from the measured light's steps (0 to 63, `width` a row; every tile the same number of pixels). */
export function tileLights(steps: Uint8Array, width: number): number[] {
  const [across, down] = METER_TILES;
  const height = steps.length / width, w = width / across, h = height / down;
  const lights: number[] = [];
  const histogram = new Uint32Array(METER_BINS);
  for (let ty = 0; ty < down; ty++) {
    for (let tx = 0; tx < across; tx++) {
      histogram.fill(0);
      for (let y = ty * h; y < (ty + 1) * h; y++) for (let x = tx * w; x < (tx + 1) * w; x++) histogram[Math.min(steps[y * width + x], METER_BINS - 1)]++;
      const middle = METER_PERCENTILES.reduce((total: number, share) => total + percentile(histogram, w * h, share), 0) / METER_PERCENTILES.length;
      lights.push(middle / (METER_BINS - 1) * METER_REACH);
    }
  }
  return lights;
}

/** The exposure the game's meter asks for, in stops, before the range: from the tiles' light in a frame drawn at `exposure` stops. */
export function meteredExposure(lights: readonly number[], exposure: number): number {
  let sum = 0, logs = 0, weights = 0;
  lights.forEach((light, i) => {
    const weight = tileWeight(i % METER_TILES[0], Math.floor(i / METER_TILES[0]));
    sum += weight * light;
    logs += weight * Math.log2(light + 1e-5);
    weights += weight;
  });
  const meanLog = logs / weights, logMean = Math.log2(sum / weights + 1e-5);
  return exposure - (meanLog + METER_SENSITIVITY * (logMean - meanLog)) + METER_AIM_EV;
}

/** The camera's exposure over time, in stops, within `range`: `aim` with each measured target, `step` each frame. */
export function easedExposure(range: readonly [number, number], start = range[0]) {
  let value = start;
  /** Told to adapt at once: the readings it has taken so (null: it eases). */
  let settling: number | null = 0;
  let targets: { target: number, at: number }[] = [];
  return {
    get value() { return value; },
    /** Whether it eases, and does not wait for the light of a new view. */
    get settled() { return settling === null; },
    /** As at the start: nothing measured yet. */
    restart() {
      value = start;
      settling = 0;
      targets = [];
    },
    /** The next targets are taken at once. */
    jump() {
      settling = 0;
      targets = [];
    },
    aim(wanted: number, at: number) {
      const target = Math.min(Math.max(wanted, range[0]), range[1]);
      if (settling === null) {
        targets.push({ target, at });
        return;
      }
      value += (target - value) * METER_INSTANT;
      if (Math.abs(target - value) > SETTLED_EV && ++settling < SETTLING_READINGS) return;
      value = target;
      settling = null;
      targets = [{ target, at }];
    },
    step(seconds: number, at: number) {
      if (settling !== null || targets.length === 0) return;
      const { target } = targets[targets.length - 1];
      // The last target stands until there is another, however old
      targets = targets.filter((t, i) => i === targets.length - 1 || at - t.at <= METER_STEADY_SECONDS);
      const steady = target > value ? targets.every(t => t.target > value) : targets.every(t => t.target < value);
      if (steady) value += Math.min(Math.max((target - value) * METER_SPEED * seconds, -METER_STEP_EV), METER_STEP_EV);
    },
  };
}

/** The measuring's name in a material's program cache key. */
export const METER_PATCH = 'game-meter';
const LUMINANCE = `vec3(${METER_LUMINANCE.join(', ')})`;

/** Exact (the sun's pass, shbc 1980331037): the share of a light's light a surface turns back as if it were white. */
export const METER_DIRECT = /* glsl */ `
float gameMeterShare( vec3 l, vec3 n, vec3 v, vec3 color, float metal, float rough ) {
	float nl = clamp( dot( n, l ), 0.0, 1.0 ), nv = clamp( dot( n, v ), 0.0, 1.0 ), lh = clamp( dot( l, normalize( l + v ) ), 0.0, 1.0 );
	float f0 = mix( 0.04, dot( color, ${LUMINANCE} ), metal ), smooth1 = 1.0 - rough;
	float low = min( f0, smooth1 ) + max( f0 - smooth1, 0.0 ) * smooth1, e = mix( low, f0, metal );
	float fresnel = e + ( max( smooth1, e ) - e ) * pow( 1.0 - lh, 5.0 ), d = rough * ( 2.0 * lh * lh + 0.5 ) - 1.0;
	return nl * ( 1.0 - rough / 3.0 ) * ( 1.0 + d * pow( 1.0 - nl, 5.0 ) ) * ( 1.0 + d * pow( 1.0 - nv, 5.0 ) ) * ( 1.0 - fresnel );
}`;
const METER_TOP = /* glsl */ `
uniform float gameMeterExposure;
float gameMeterDirect = 0.0;
${METER_DIRECT}
`;
/** After a material's own color: the light on it, before the exposure, in the picture's alpha (nothing reads a solid piece's). */
const meterEnd = (occluded: boolean, kept: boolean) => /* glsl */ `#include <opaque_fragment>
{
	float meterOcclusion = ${occluded ? 'min( gameAoSeen, gameAoGrain )' : '1.0'};
	#ifdef USE_AOMAP
		meterOcclusion = min( meterOcclusion, ambientOcclusion );
	#endif
	float meterF0 = mix( 0.04, dot( diffuseColor.rgb, ${LUMINANCE} ), metalnessFactor );
	float meterF = meterF0 + ( max( 1.0 - roughnessFactor, meterF0 ) - meterF0 ) * pow( 1.0 - saturate( dot( geometryNormal, geometryViewDir ) ), 5.0 );
	float meterLight = dot( irradiance, ${LUMINANCE} )${kept ? ' / max( gameKept( material, geometryNormal, geometryViewDir ), 0.001 )' : ''} * meterOcclusion * ( 1.0 - meterF ) + gameMeterDirect;
	gl_FragColor.a = meterLight * RECIPROCAL_PI + dot( reflectedLight.indirectDiffuse * gameMeterExposure + reflectedLight.directSpecular, ${LUMINANCE} );
}`;

/** Each light's call of the shader's direct light (alone behind an if in the cascades'). */
const DIRECT_CALL = /RE_Direct\( directLight,[^;]*;/g;

/** A lit solid material's fragment shader with the light on it in its alpha, or null when it is not one this knows. */
export function meteredFragment(fragment: string, lights: string): string | null {
  const whole = fragment.replace('#include <lights_fragment_begin>', () => lights);
  if (!['void main() {', '#include <opaque_fragment>', 'metalness'].every(part => whole.includes(part)) || whole.search(DIRECT_CALL) < 0 || whole.includes('gameMeterDirect')) return null;
  const occluded = whole.includes('gameAoSeen');
  return METER_TOP + whole
    .replace(DIRECT_CALL, call => `{ gameMeterDirect += dot( directLight.color, ${LUMINANCE} ) * gameMeterShare( directLight.direction, geometryNormal, geometryViewDir, diffuseColor.rgb, metalnessFactor, roughnessFactor )${occluded ? ' * gameAoLeft( gameAoLight, geometryNormal, directLight.direction )' : ''}; ${call} }`)
    .replace('#include <opaque_fragment>', meterEnd(occluded, whole.includes('float gameKept(')));
}

/** A shader's last brace, before which a sky pixel's light goes into its alpha. */
export const meteredSky = (fragment: string): string =>
  fragment.replace(/\}\s*$/, `  gl_FragColor.a = ${METER_SKY.toFixed(1)} * dot(gl_FragColor.rgb, ${LUMINANCE});\n}`);

const VERTEX = /* glsl */ `
varying vec2 vUv;
void main() { vUv = uv; gl_Position = vec4(position.xy, 0.0, 1.0); }`;

/** Four pixels of the frame, each the step its light falls in. */
const STEPS = /* glsl */ `
precision highp float;
varying vec2 vUv;
uniform sampler2D frame, panes;
uniform float exposure;
uniform vec2 quarter;
float stepOf(vec2 at) {
  ivec2 size = textureSize(frame, 0);
  float light = (texelFetch(frame, clamp(ivec2(at * vec2(size)), ivec2(0), size - 1), 0).a + texture2D(panes, at).r) * exposure;
  return (light > 0.0 ? floor(min(light / ${METER_REACH.toFixed(1)}, 1.0) * ${(METER_BINS - 1).toFixed(1)}) : 0.0) / 255.0;
}
void main() {
  gl_FragColor = vec4(stepOf(vUv - quarter), stepOf(vUv + quarter * vec2(1.0, -1.0)), stepOf(vUv + quarter * vec2(-1.0, 1.0)), stepOf(vUv + quarter));
}`;

/** What the meter asks of the renderer: WebGL's own. */
export interface MeterRenderer extends PaneRenderer {
  readRenderTargetPixelsAsync?(target: unknown, x: number, y: number, width: number, height: number, buffer: Uint8Array): Promise<unknown>;
}

/**
 * The game's exposure of a frame, kept in `exposed` (2 to its stops): `look` before the frame is drawn (its materials
 * write the light on them, and the exposure takes its step), `measure` once it is. When a reading cannot be had, the
 * exposure stays at the range's minimum for good.
 */
export function gameMeter(THREE: Three, renderer: MeterRenderer, frame: InstanceType<Three['Texture']>, exposed: { value: number }, range: readonly [number, number], now = () => performance.now(), depth: InstanceType<Three['Texture']> | null = null) {
  const [width, height] = METER_SIZE;
  const target = new THREE.WebGLRenderTarget(width, height, { minFilter: THREE.NearestFilter, magFilter: THREE.NearestFilter, depthBuffer: false });
  const panes = meterPanes(THREE, renderer, [width * 2, height * 2], {
    luminance: LUMINANCE, metered: fragment => meteredFragment(fragment, THREE.ShaderChunk.lights_fragment_begin), uniforms: { gameMeterExposure: exposed }, depth,
  });
  const material = new THREE.ShaderMaterial({
    vertexShader: VERTEX, fragmentShader: STEPS, depthTest: false, depthWrite: false,
    uniforms: { frame: { value: frame }, panes: { value: panes.texture }, exposure: exposed, quarter: { value: new THREE.Vector2(0.25 / width, 0.25 / height) } },
  });
  const quad = new THREE.Mesh(new THREE.PlaneGeometry(2, 2), material);
  quad.frustumCulled = false;
  const scene = new THREE.Scene();
  scene.name = 'game-meter';
  scene.add(quad);
  const flat = flatCamera(THREE);
  const eased = easedExposure(range), reads = readBack(renderer, width, height);
  const ready = new WeakSet<Material>();
  const place = new THREE.Vector3(), was = new THREE.Vector3(), way = new THREE.Vector3(), before = new THREE.Vector3();
  /** What was looked at last, and when it was measured. */
  let seenLast: { shown: Object3D, camera: Camera } | null = null, measured = -Infinity;
  let frames = 0, view = 0, last = now(), reading = false, broken = false, underway: Promise<void> = Promise.resolve();

  const join = (piece: Material, sky: boolean) => {
    if (ready.has(piece) || piece.userData[DRAWN_AS]) return;
    ready.add(piece);
    const own = piece as InstanceType<Three['ShaderMaterial']> & { isMeshStandardMaterial?: boolean };
    if (sky) {
      own.fragmentShader = meteredSky(own.fragmentShader);
      own.needsUpdate = true;
    } else if (own.transparent || own.blending === THREE.CustomBlending) {
      // What lies over the solid pieces by its opacity covers the light on them by as much; what adds its own leaves it as it is
      const covering = covers(THREE, own);
      if (own.blending === THREE.NormalBlending) Object.assign(own, { blendSrc: own.premultipliedAlpha ? THREE.OneFactor : THREE.SrcAlphaFactor, blendDst: THREE.OneMinusSrcAlphaFactor, blendEquation: THREE.AddEquation });
      else if (own.blending !== THREE.CustomBlending) return;
      Object.assign(own, { blending: THREE.CustomBlending, blendSrcAlpha: THREE.ZeroFactor, blendDstAlpha: covering ? THREE.OneMinusSrcAlphaFactor : THREE.OneFactor, blendEquationAlpha: THREE.AddEquation });
    } else if (own.isMeshStandardMaterial && !own.alphaToCoverage) {
      joinShader(own, METER_PATCH, shader => {
        const metered = meteredFragment(shader.fragmentShader, THREE.ShaderChunk.lights_fragment_begin);
        if (!metered) return;
        shader.uniforms['gameMeterExposure'] = exposed;
        shader.fragmentShader = metered;
      });
    }
  };

  const joinAll = (shown: Object3D) => {
    panes.join(shown);
    shown.traverse(part => {
      const mesh = part as Mesh;
      if (!mesh.material) return;
      for (const m of Array.isArray(mesh.material) ? mesh.material : [mesh.material]) join(m, mesh.name === 'game-sky');
    });
  };

  /** A reading of the light of `seen`, drawn at `drawnAt` stops, has come (null: there will be none). */
  const come = (steps: Uint8Array | null, seen: number, drawnAt: number) => {
    reading = false;
    if (!steps) {
      broken = true;
      exposed.value = 2 ** range[0];
    } else if (seen === view) eased.aim(meteredExposure(tileLights(steps, width * 4), drawnAt), now() / 1000); // (else of the view before a jump: not this one's)
  };

  return {
    target,
    material,
    eased,
    /** The materials there write the light on them from now on: before their shaders are made, so that they are made once. */
    join: joinAll,
    /** What was measured so far was not the picture (a drawing with nothing in it): the exposure starts anew, and a reading still to come does not count. */
    restart() {
      view++;
      frames = 0;
      measured = -Infinity;
      eased.restart();
      exposed.value = 2 ** eased.value;
    },
    /** Before a frame of `shown` from `camera`: its new materials joined (looked for now and then), a jump seen, the exposure's step. */
    look(shown: Object3D, camera: Camera) {
      reads?.look();
      if (broken) return;
      if (frames++ % 60 === 0) joinAll(shown);
      seenLast = { shown, camera };
      const at = now();
      camera.getWorldPosition(place);
      camera.getWorldDirection(way);
      if (frames > 1 && (place.distanceTo(was) > JUMP_METERS || way.angleTo(before) > THREE.MathUtils.degToRad(JUMP_DEGREES))) {
        view++;
        eased.jump();
      }
      was.copy(place);
      before.copy(way);
      eased.step(Math.min((at - last) / 1000, 0.1), at / 1000);
      last = at;
      exposed.value = 2 ** eased.value;
    },
    /** Settles once no reading is underway: one that comes back while the card makes shaders holds the page up until they are made. */
    settled: () => reads?.settled() ?? underway,
    /** After the frame: its light's steps, asked for and not waited for (one reading at a time). */
    measure() {
      if (broken || reading || (eased.settled && now() - measured < METER_EVERY_SECONDS * 1000)) return;
      measured = now();
      const drawnAt = eased.value, seen = view;
      if (seenLast) panes.draw(seenLast.shown, seenLast.camera);
      renderer.setRenderTarget(target);
      renderer.render(scene, flat);
      reading = true;
      if (reads) {
        reads.ask(steps => { come(steps, seen, drawnAt); });
        return;
      }
      const steps = new Uint8Array(width * height * 4);
      underway = Promise.resolve().then(() => {
        if (!renderer.readRenderTargetPixelsAsync) throw new Error('no reading');
        return renderer.readRenderTargetPixelsAsync(target, 0, 0, width, height, steps);
      }).then(() => { come(steps, seen, drawnAt); }, () => { come(null, seen, drawnAt); });
    },
    dispose() {
      broken = true;
      reads?.dispose();
      target.dispose();
      material.dispose();
      quad.geometry.dispose();
      panes.dispose();
    },
  };
}

export type GameMeter = ReturnType<typeof gameMeter>;
