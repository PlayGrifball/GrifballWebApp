/**
 * Halo Infinite's temporal antialiasing (its pixel shader shbc -353443994, technique 10 of exsh 4, chosen by 0x140690ec0),
 * for a frame drawn with ONE sample a pixel: each frame is drawn a part of a pixel aside, and most of what is shown is
 * what the frames before it showed there, held within what this frame shows around the pixel.
 *
 * EXACT, exe 6.10026.19225.0:
 * - the eight places in a pixel (0x140722b10, `taa_jitter_kernel` 3);
 * - the settings (their defaults: blend 0.1, sharpness 1.8, antiflicker 10 with 0.8 of the history's own edges, zone clip
 *   1, depth 0.02);
 * - the formulas: the filters of the new frame by the blend, the history's sharpening, the two boxes it is held in (the
 *   cross of five and the square of nine, three times as wide where nothing moves), the flicker's rule, and how much the
 *   new frame counts: 1 where there is no history, then 1/2, 1/3 .. down to 0.1, and up at once by 30 times what the
 *   history had to be changed to lie in its box;
 * - what the effects cover (gameEffectMask.ts): their mask m makes the new frame count 0.1 + 0.9 m there, a frame after
 *   them too, without the two rules before, and the pixel is taken (1 - m) of the way aside;
 * - what is refused: a place outside the last frame, and one where something nearer stood before (shbc 1163306466 makes
 *   the depth and carries a near edge's movement one pixel out).
 * INFERRED: the picture it works on is the GRADED one, in PQ, after the bloom, the shoulder and the grade table, not the
 * light: the composite to the screen (0x1404a5028), which reads PQ, takes this pass's result, and without this
 * antialiasing the very surface that this pass reads.
 * OURS: how far a pixel moved is worked out from the depth and the camera, and for a player from the way their figure
 * went, as there is no picture of the movement here; the depth's near plane is this camera's.
 */
import { DEPTH_GLSL, flatCamera } from './gameDepth';

type Three = typeof import('three');
type Texture = InstanceType<Three['Texture']>;
type PerspectiveCamera = InstanceType<Three['PerspectiveCamera']>;

/** Exact: the places in a pixel, frame after frame (a pixel's parts, from its corner). */
export const JITTER: readonly (readonly [number, number])[] = [
  [0.5, 0.3333], [0.25, 0.6667], [0.75, 0.1111], [0.125, 0.4444], [0.625, 0.7778], [0.375, 0.2222], [0.875, 0.5556], [0.0625, 0.8889],
];
export const TEMPORAL = { blend: 0.1, sharpness: 1.8, antiFlicker: 10, historyBias: 0.8, clipped: 30, depth: 0.02 } as const;
/** Who moves on their own: the most that are followed. */
export const MOVERS = 9;

const VERTEX = 'varying vec2 vUv; void main() { vUv = uv; gl_Position = vec4(position.xy, 0.0, 1.0); }';
export const RESOLVE = /* glsl */ `
layout(location = 0) out vec4 shown;
layout(location = 1) out vec4 kept;
varying vec2 vUv;
${DEPTH_GLSL}
uniform sampler2D frame, before, beforeDepth, depthMap, armsMap, maskMap;
uniform vec2 size, jitter, range;
uniform mat4 toWorld, wasSeen, isSeen;
uniform vec4 moversNow[${MOVERS}], moversWas[${MOVERS}];
uniform int movers;
uniform float fresh, arms, masked;
float luma(vec3 c) { return dot(c, vec3(0.3086, 0.6094, 0.082)); }
ivec2 inside(ivec2 p) { return clamp(p, ivec2(0), ivec2(size) - 1); }
vec3 at(ivec2 p) { return texelFetch(frame, inside(p), 0).rgb; }
vec3 turned(vec3 v, float yaw) { float c = cos(yaw), s = sin(yaw); return vec3(c * v.x + s * v.z, v.y, c * v.z - s * v.x); }
// How near: 1 at the camera's near plane, 0 far off (the game's reversed depth)
float nearness(float away) { return range.x / max(away, range.x); }
float drawnDepth(ivec2 p) { return texelFetch(depthMap, inside(p), 0).x; }
float nearAt(ivec2 p) { return mix(range.x / range.y, 1.0, abs(DEPTH_FAR - drawnDepth(p))); }
// What is at a pixel, moved since the frame before: pixels across and up, how near it was, and 1 when it has no before
vec4 movement(ivec2 p) {
  vec4 place = toWorld * vec4((vec2(p) + 0.5) / size * 2.0 - 1.0, DEPTH_IN_CLIP(drawnDepth(p)), 1.0);
  place.xyz /= place.w;
  vec3 was = place.xyz;
  float lost = 0.0;
  for (int i = 0; i < movers; i++) {
    vec3 off = place.xyz - moversNow[i].xyz;
    // A player's figure, their weapon with it: from just over the floor they stand on to over their head
    if (abs(off.y - 1.35) < 1.32 && dot(off.xz, off.xz) < 1.7) {
      was = moversWas[i].xyz + turned(turned(off, -moversNow[i].w), moversWas[i].w);
      lost = distance(moversWas[i].xyz, moversNow[i].xyz) > 3.0 ? 1.0 : 0.0;
      break;
    }
  }
  vec4 seenWas = wasSeen * vec4(was, 1.0), seenNow = isSeen * vec4(place.xyz, 1.0);
  if (seenWas.w <= 0.0) return vec4(0.0, 0.0, 0.0, 1.0);
  return vec4((seenWas.xy / seenWas.w - seenNow.xy / seenNow.w) * 0.5 * size, nearness(seenWas.w), lost);
}
void main() {
  ivec2 here = ivec2(gl_FragCoord.xy);
  bool onArms = arms > 0.5 && !DEPTH_EMPTY(texelFetch(armsMap, here, 0).x);
  // Where an effect lies on the picture the frames before count for less, and the pixel is taken where it was drawn
  float mask = masked > 0.5 && !onArms ? texelFetch(maskMap, here, 0).r : 0.0;
  vec2 spot = vUv * size - (1.0 - mask) * jitter;
  ivec2 p = ivec2(floor(spot));
  vec2 f = spot - vec2(p);
  vec3 c = at(p), n = at(p + ivec2(0, 1)), s = at(p - ivec2(0, 1)), e = at(p + ivec2(1, 0)), w = at(p - ivec2(1, 0));
  vec3 ne = at(p + ivec2(1, 1)), se = at(p + ivec2(1, -1)), sw = at(p - ivec2(1, 1)), nw = at(p + ivec2(-1, 1));
  // The nearest of the pixel and the four beside it, whose movement it takes, and what lies behind a thin piece
  float own = nearAt(p), nearest = own, behind = own;
  ivec2 toward = ivec2(0);
  vec4 beside = vec4(nearAt(p - ivec2(1, 0)), nearAt(p + ivec2(1, 0)), nearAt(p - ivec2(0, 1)), nearAt(p + ivec2(0, 1)));
  if (own > 0.495 * (beside.x + beside.y)) { if (0.95 * own > max(beside.x, beside.y)) behind = min(beside.x, beside.y); }
  else { nearest = max(beside.x, beside.y); toward = ivec2(beside.x > beside.y ? -1 : 1, 0); }
  if (own > 0.495 * (beside.z + beside.w)) { if (0.95 * own > max(beside.z, beside.w)) behind = min(beside.z, beside.w); }
  else if (max(beside.z, beside.w) > nearest) { nearest = max(beside.z, beside.w); toward = ivec2(0, beside.z > beside.w ? -1 : 1); }
  vec4 moved = movement(p);
  float since = sqrt(own) - sqrt(moved.z), keep = abs(moved.x) + abs(moved.y) < 0.3 ? behind : own;
  if (nearest > own) {
    vec4 edge = movement(p + toward);
    float apart = abs(edge.x - moved.x) + abs(edge.y - moved.y);
    if (apart > 0.25) moved = vec4(edge.xyz, max(edge.w, moved.w));
    if (apart > 0.3) keep = nearest;
  }
  // The arms before the camera go with it
  if (onArms) { moved = vec4(0.0); since = 0.0; nearest = keep = 1.0; }
  kept = vec4(sqrt(keep), mask, 0.0, 1.0);
  vec2 from = vUv + moved.xy / size, step1 = 1.0 / size;
  float speed = max(abs(moved.x), abs(moved.y));
  bool lost = fresh > 0.5 || moved.w > 0.5 || max(abs(from.x - 0.5), abs(from.y - 0.5)) > 0.5
    || mask == 0.0 && texture2D(beforeDepth, from).x + since - sqrt(nearest) > ${TEMPORAL.depth} * sqrt(nearest) + 1.0 / 1024.0;
  float weight = 1.0;
  vec3 held = vec3(0.0);
  if (!lost) {
    // What was shown there, sharpened back by how far the place is from a pixel's middle
    vec4 last = texture2D(before, from);
    vec3 h = last.rgb;
    vec3 hn = texture2D(before, from + vec2(0.0, step1.y)).rgb, hs = texture2D(before, from - vec2(0.0, step1.y)).rgb;
    vec3 he = texture2D(before, from + vec2(step1.x, 0.0)).rgb, hw = texture2D(before, from - vec2(step1.x, 0.0)).rgb;
    vec2 aside = abs(fract(from * size) - 0.5) * ${TEMPORAL.sharpness};
    vec3 sharp = h + 0.5 * ((h - 0.5 * (he + hw)) * aside.x + (h - 0.5 * (hn + hs)) * aside.y);
    // A thin edge in this frame that what was shown has not: likely to flicker
    float lc = luma(c), ln = luma(n), ls = luma(s), le = luma(e), lw = luma(w), lh = luma(h);
    float across = min(min(abs(le - lc), abs(lw - lc)), abs(lc - 0.5 * (le + lw)));
    float along = min(min(abs(ln - lc), abs(ls - lc)), abs(lc - 0.5 * (ln + ls)));
    float edges = min(abs(luma(hn) - lh), abs(luma(hs) - lh)) + min(abs(luma(he) - lh), abs(luma(hw) - lh));
    float flicker = clamp((abs(across - along) - ${TEMPORAL.historyBias} * edges) * ${TEMPORAL.antiFlicker.toFixed(1)}, 0.0, 1.0);
    // Held within this frame's colors round the pixel
    float wide = 3.0 - 2.0 * clamp((speed - 1.0) * 0.5, 0.0, 1.0);
    vec3 low = min(c, min(min(n, s), min(e, w))), high = max(c, max(max(n, s), max(e, w)));
    vec3 lower = min(low, min(min(ne, se), min(sw, nw))), higher = max(high, max(max(ne, se), max(sw, nw)));
    vec3 middle = 0.5 * (low + high), reach = (high - middle) * wide;
    vec3 middle9 = 0.5 * (lower + higher), reach9 = (higher - middle9) * wide;
    held = mix(clamp(sharp, middle - reach, middle + reach), clamp(sharp, middle9 - reach9, middle9 + reach9), 0.6);
    // How much the new frame counts: as one more of the frames held so far, and more where they were wrong
    vec3 wrong = abs(held - sharp);
    float covered = max(mask, texture2D(beforeDepth, from).y);
    weight = covered > 0.0 ? mix(${TEMPORAL.blend}, 1.0, covered) : max(clamp(${TEMPORAL.clipped.toFixed(1)} * max(wrong.r, max(wrong.g, wrong.b)) + ${TEMPORAL.blend}, 0.0, 1.0), last.a / (1.0 + last.a));
    if (weight < 1.0) weight *= 1.0 - clamp(flicker * (1.0 + 0.035 * speed), 0.0, 1.0);
  }
  vec3 now = c;
  if (weight > 0.2) {
    vec2 a = 1.0 - f, far = weight > 0.5 ? 0.5 * f * f : 0.5 * f * f * f, near = weight > 0.5 ? 0.5 * a * a : 0.5 * a * a * a, mid = 1.0 - far - near;
    now = (nw * near.x + n * mid.x + ne * far.x) * far.y + (w * near.x + c * mid.x + e * far.x) * mid.y + (sw * near.x + s * mid.x + se * far.x) * near.y;
  }
  shown = vec4(mix(held, now, weight), weight);
}`;

export interface TemporalRenderer { setRenderTarget(target: unknown): void, getRenderTarget(): unknown, render(scene: InstanceType<Three['Object3D']>, camera: InstanceType<Three['Camera']>): void }
/** Something that moves on its own: where it is (the scene's axes) and its turn about the upright. */
export interface Mover { readonly position: { x: number, y: number, z: number }, readonly yaw: number }

/** `depth` is the solid pieces' depth and `arms` the arms' (drawn over the court with a depth of their own), both drawn aside as the frame is; `mask` where effects lie on it (gameEffectMask.ts). */
export function gameTemporal(THREE: Three, renderer: TemporalRenderer, depth: Texture, arms: Texture | null, mask: Texture | null = null) {
  /** What is shown, with how much its last frame counted (alpha), how near what is there is, and the effects' mask. */
  const made = () => {
    const target = new THREE.WebGLRenderTarget(1, 1, { count: 2, type: THREE.HalfFloatType, depthBuffer: false, minFilter: THREE.LinearFilter, magFilter: THREE.LinearFilter });
    target.textures[1].format = THREE.RGFormat;
    return target;
  };
  let shown = made(), last = made();
  const vectors = () => Array.from({ length: MOVERS }, () => new THREE.Vector4());
  const uniforms = {
    frame: { value: null as Texture | null }, before: { value: null as Texture | null }, beforeDepth: { value: null as Texture | null },
    depthMap: { value: depth }, armsMap: { value: arms }, arms: { value: 0 }, maskMap: { value: mask }, masked: { value: mask ? 1 : 0 }, range: { value: new THREE.Vector2(0.1, 1000) },
    size: { value: new THREE.Vector2(1, 1) }, jitter: { value: new THREE.Vector2() },
    toWorld: { value: new THREE.Matrix4() }, wasSeen: { value: new THREE.Matrix4() }, isSeen: { value: new THREE.Matrix4() },
    moversNow: { value: vectors() }, moversWas: { value: vectors() }, movers: { value: 0 }, fresh: { value: 1 },
  };
  const material = new THREE.ShaderMaterial({ name: 'game-temporal', vertexShader: VERTEX, fragmentShader: RESOLVE, uniforms, glslVersion: THREE.GLSL3, depthTest: false, depthWrite: false });
  const quad = new THREE.Mesh(new THREE.PlaneGeometry(2, 2), material);
  quad.frustumCulled = false;
  const screen = new THREE.Scene();
  screen.name = 'game-temporal';
  screen.add(quad);
  const flat = flatCamera(THREE);
  const straight = new THREE.Matrix4(), straightBack = new THREE.Matrix4(), place = new THREE.Vector3(), way = new THREE.Vector3(), placeWas = new THREE.Vector3(Infinity), wayWas = new THREE.Vector3();
  let turn = 0;
  let was = new Map<unknown, InstanceType<Three['Vector4']>>();
  let dropped = true;
  return {
    material,
    /** Sets the camera a part of a pixel aside for the frame; `straighten` puts it back. */
    aside(camera: PerspectiveCamera, width: number, height: number) {
      const [x, y] = JITTER[turn++ & 7], j = uniforms.jitter.value.set(x - 0.5, y - 0.5);
      if (shown.width !== width || shown.height !== height) {
        shown.setSize(width, height);
        last.setSize(width, height);
        uniforms.size.value.set(width, height);
        dropped = true;
      }
      camera.updateMatrixWorld();
      uniforms.range.value.set(camera.near, camera.far);
      straight.copy(camera.projectionMatrix);
      straightBack.copy(camera.projectionMatrixInverse);
      uniforms.isSeen.value.multiplyMatrices(camera.projectionMatrix, camera.matrixWorldInverse);
      // A pixel's middle shows what is this far aside of it
      camera.projectionMatrix.elements[8] += 2 * j.x / width;
      camera.projectionMatrix.elements[9] += 2 * j.y / height;
      camera.projectionMatrixInverse.copy(camera.projectionMatrix).invert();
      uniforms.toWorld.value.multiplyMatrices(camera.matrixWorld, camera.projectionMatrixInverse);
      camera.getWorldPosition(place);
      camera.getWorldDirection(way);
      if (place.distanceTo(placeWas) > 3 || way.dot(wayWas) < 0.94) dropped = true;
      placeWas.copy(place);
      wayWas.copy(way);
    },
    straighten(camera: PerspectiveCamera) {
      camera.projectionMatrix.copy(straight);
      camera.projectionMatrixInverse.copy(straightBack);
    },
    /** The picture to show of this graded `frame`; `withArms` when the arms were drawn over the court. */
    resolve(frame: Texture, moving: Iterable<readonly [unknown, Mover]>, withArms = false): Texture {
      uniforms.arms.value = withArms && arms ? 1 : 0;
      let count = 0;
      const now = new Map<unknown, InstanceType<Three['Vector4']>>();
      for (const [who, { position, yaw }] of moving) {
        if (count === MOVERS) break;
        const at = uniforms.moversNow.value[count].set(position.x, position.y, position.z, yaw);
        uniforms.moversWas.value[count++].copy(was.get(who) ?? at);
        now.set(who, at.clone());
      }
      was = now;
      uniforms.movers.value = count;
      uniforms.frame.value = frame;
      uniforms.before.value = shown.textures[0];
      uniforms.beforeDepth.value = shown.textures[1];
      uniforms.fresh.value = dropped ? 1 : 0;
      dropped = false;
      [shown, last] = [last, shown];
      const held = renderer.getRenderTarget();
      renderer.setRenderTarget(shown);
      renderer.render(screen, flat);
      renderer.setRenderTarget(held);
      uniforms.wasSeen.value.copy(uniforms.isSeen.value);
      return shown.textures[0];
    },
    dispose() {
      shown.dispose();
      last.dispose();
      material.dispose();
      quad.geometry.dispose();
    },
  };
}
export type GameTemporal = ReturnType<typeof gameTemporal>;
