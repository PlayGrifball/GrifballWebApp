/**
 * Halo Infinite's temporal antialiasing (its pixel shader shbc -353443994, chosen by 0x140690ec0), for a frame drawn
 * with ONE sample a pixel: each frame is drawn a part of a pixel aside, and most of what is shown is what the frames
 * before it showed there, held within what this frame shows around the pixel.
 *
 * EXACT: the eight places in a pixel (0x140722b10, `taa_jitter_kernel` 3), the settings (their defaults: blend 0.1, no
 * variable blending, sharpness 1.8, antiflicker 10 with 0.8 of the history's own edges, zone clip 1), and the shader's
 * formulas: the filters of the new frame by the blend, the history's sharpening, the two boxes it is held in (the cross
 * of five and the square of nine, three times as wide where nothing moves), and the flicker's rule.
 * OURS: how far a pixel moved is worked out from the depth and the camera, and for a player from the way their figure
 * went, as there is no picture of the movement here.
 */
type Three = typeof import('three');
type Texture = InstanceType<Three['Texture']>;
type PerspectiveCamera = InstanceType<Three['PerspectiveCamera']>;

/** Exact: the places in a pixel, frame after frame (a pixel's parts, from its corner). */
export const JITTER: readonly (readonly [number, number])[] = [
  [0.5, 0.3333], [0.25, 0.6667], [0.75, 0.1111], [0.125, 0.4444], [0.625, 0.7778], [0.375, 0.2222], [0.875, 0.5556], [0.0625, 0.8889],
];
export const TEMPORAL = { blend: 0.1, sharpness: 1.8, antiFlicker: 10, historyBias: 0.8 } as const;
/** Who moves on their own: the most that are followed. */
export const MOVERS = 9;

const VERTEX = 'varying vec2 vUv; void main() { vUv = uv; gl_Position = vec4(position.xy, 0.0, 1.0); }';
export const RESOLVE = /* glsl */ `
varying vec2 vUv;
uniform sampler2D frame, before, depthMap;
uniform vec2 size, jitter;
uniform mat4 toWorld, wasSeen, isSeen;
uniform vec4 moversNow[${MOVERS}], moversWas[${MOVERS}];
uniform int movers;
uniform float exposure, fresh;
float luma(vec3 c) { return dot(c, vec3(0.3086, 0.6094, 0.082)) * exposure; }
vec3 at(ivec2 p) { return min(texelFetch(frame, clamp(p, ivec2(0), ivec2(size) - 1), 0).rgb, vec3(65504.0)); }
vec3 turned(vec3 v, float yaw) { float c = cos(yaw), s = sin(yaw); return vec3(c * v.x + s * v.z, v.y, c * v.z - s * v.x); }
void main() {
  vec2 spot = vUv * size - jitter;
  ivec2 p = ivec2(floor(spot));
  vec2 f = spot - vec2(p);
  vec4 centre = texelFetch(frame, clamp(p, ivec2(0), ivec2(size) - 1), 0);
  if (fresh > 0.5) { gl_FragColor = centre; return; }
  vec3 c = at(p), n = at(p + ivec2(0, 1)), s = at(p - ivec2(0, 1)), e = at(p + ivec2(1, 0)), w = at(p - ivec2(1, 0));
  vec3 ne = at(p + ivec2(1, 1)), se = at(p + ivec2(1, -1)), sw = at(p - ivec2(1, 1)), nw = at(p + ivec2(-1, 1));
  // Where this pixel was in the frame before
  float depth = texelFetch(depthMap, clamp(p, ivec2(0), ivec2(size) - 1), 0).x;
  vec4 place = toWorld * vec4(vec3((vec2(p) + 0.5) / size, depth) * 2.0 - 1.0, 1.0);
  place.xyz /= place.w;
  vec3 was = place.xyz;
  bool lost = false;
  for (int i = 0; i < movers; i++) {
    vec3 off = place.xyz - moversNow[i].xyz;
    // A player's figure, their weapon with it: from just over the floor they stand on to over their head
    if (abs(off.y - 1.35) < 1.32 && dot(off.xz, off.xz) < 1.7) {
      was = moversWas[i].xyz + turned(turned(off, -moversNow[i].w), moversWas[i].w);
      lost = distance(moversWas[i].xyz, moversNow[i].xyz) > 3.0;
      break;
    }
  }
  vec4 seenWas = wasSeen * vec4(was, 1.0), seenNow = isSeen * vec4(place.xyz, 1.0);
  vec2 moved = (seenWas.xy / seenWas.w - seenNow.xy / seenNow.w) * 0.5;
  if (seenWas.w <= 0.0) lost = true;
  vec2 from = vUv + moved, step1 = 1.0 / size;
  float speed = max(abs(moved.x * size.x), abs(moved.y * size.y));
  float weight = lost || max(abs(from.x - 0.5), abs(from.y - 0.5)) > 0.5 ? 1.0 : ${TEMPORAL.blend};
  // What was shown there, sharpened back by how far the place is from a pixel's middle
  vec3 h = texture2D(before, from).rgb;
  vec3 hn = texture2D(before, from + vec2(0.0, step1.y)).rgb, hs = texture2D(before, from - vec2(0.0, step1.y)).rgb;
  vec3 he = texture2D(before, from + vec2(step1.x, 0.0)).rgb, hw = texture2D(before, from - vec2(step1.x, 0.0)).rgb;
  vec2 aside = abs(fract(from * size) - 0.5) * ${TEMPORAL.sharpness};
  vec3 held = h + 0.5 * ((h - 0.5 * (he + hw)) * aside.x + (h - 0.5 * (hn + hs)) * aside.y);
  // A thin edge in this frame that what was shown has not: likely to flicker
  float lc = luma(c), ln = luma(n), ls = luma(s), le = luma(e), lw = luma(w), lh = luma(h);
  float across = min(min(abs(le - lc), abs(lw - lc)), abs(lc - 0.5 * (le + lw)));
  float along = min(min(abs(ln - lc), abs(ls - lc)), abs(lc - 0.5 * (ln + ls)));
  float shown = min(abs(luma(hn) - lh), abs(luma(hs) - lh)) + min(abs(luma(he) - lh), abs(luma(hw) - lh));
  float flicker = clamp((abs(across - along) - ${TEMPORAL.historyBias} * shown) * ${TEMPORAL.antiFlicker.toFixed(1)}, 0.0, 1.0);
  if (weight < 1.0) {
    // Held within this frame's colors round the pixel
    float wide = 3.0 - 2.0 * clamp((speed - 1.0) * 0.5, 0.0, 1.0);
    vec3 low = min(c, min(min(n, s), min(e, w))), high = max(c, max(max(n, s), max(e, w)));
    vec3 lower = min(low, min(min(ne, se), min(sw, nw))), higher = max(high, max(max(ne, se), max(sw, nw)));
    vec3 middle = 0.5 * (low + high), reach = (high - middle) * wide;
    vec3 middle9 = 0.5 * (lower + higher), reach9 = (higher - middle9) * wide;
    held = mix(clamp(held, middle - reach, middle + reach), clamp(held, middle9 - reach9, middle9 + reach9), 0.6);
    weight *= 1.0 - clamp(flicker * (1.0 + 0.035 * speed), 0.0, 1.0);
  }
  vec3 now = c;
  if (weight > 0.2) {
    vec2 a = 1.0 - f, far = weight > 0.5 ? 0.5 * f * f : 0.5 * f * f * f, near = weight > 0.5 ? 0.5 * a * a : 0.5 * a * a * a, own = 1.0 - far - near;
    now = (nw * near.x + n * own.x + ne * far.x) * far.y + (w * near.x + c * own.x + e * far.x) * own.y + (sw * near.x + s * own.x + se * far.x) * near.y;
  }
  gl_FragColor = vec4(max(mix(held, now, weight), vec3(0.0)), centre.a);
}`;

export interface TemporalRenderer { setRenderTarget(target: unknown): void, getRenderTarget(): unknown, render(scene: InstanceType<Three['Object3D']>, camera: InstanceType<Three['Camera']>): void }
/** Something that moves on its own: where it is (the scene's axes) and its turn about the upright. */
export interface Mover { readonly position: { x: number, y: number, z: number }, readonly yaw: number }

/** `depth` is the solid pieces' depth, drawn aside as the frame is; `exposure` what the frame is multiplied by to be shown. */
export function gameTemporal(THREE: Three, renderer: TemporalRenderer, depth: Texture, exposure: { value: number }) {
  const made = () => new THREE.WebGLRenderTarget(1, 1, { type: THREE.HalfFloatType, depthBuffer: false, minFilter: THREE.LinearFilter, magFilter: THREE.LinearFilter });
  let shown = made(), last = made();
  const vectors = () => Array.from({ length: MOVERS }, () => new THREE.Vector4());
  const uniforms = {
    frame: { value: null as Texture | null }, before: { value: null as Texture | null }, depthMap: { value: depth },
    size: { value: new THREE.Vector2(1, 1) }, jitter: { value: new THREE.Vector2() },
    toWorld: { value: new THREE.Matrix4() }, wasSeen: { value: new THREE.Matrix4() }, isSeen: { value: new THREE.Matrix4() },
    moversNow: { value: vectors() }, moversWas: { value: vectors() }, movers: { value: 0 }, exposure, fresh: { value: 1 },
  };
  const material = new THREE.ShaderMaterial({ name: 'game-temporal', vertexShader: VERTEX, fragmentShader: RESOLVE, uniforms, depthTest: false, depthWrite: false });
  const quad = new THREE.Mesh(new THREE.PlaneGeometry(2, 2), material);
  quad.frustumCulled = false;
  const screen = new THREE.Scene();
  screen.name = 'game-temporal';
  screen.add(quad);
  const flat = new THREE.Camera();
  const straight = new THREE.Matrix4(), straightBack = new THREE.Matrix4(), place = new THREE.Vector3(), way = new THREE.Vector3(), placeWas = new THREE.Vector3(Infinity), wayWas = new THREE.Vector3();
  let turn = 0;
  let was = new Map<unknown, InstanceType<Three['Vector4']>>();
  let dropped = true;
  return {
    material,
    /** Nothing shown before counts any more: the picture jumped (a scrub, another view). */
    drop() { dropped = true; },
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
    /** The picture to show of this `frame`. */
    resolve(frame: Texture, moving: Iterable<readonly [unknown, Mover]>): Texture {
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
      uniforms.before.value = shown.texture;
      uniforms.fresh.value = dropped ? 1 : 0;
      dropped = false;
      [shown, last] = [last, shown];
      const held = renderer.getRenderTarget();
      renderer.setRenderTarget(shown);
      renderer.render(screen, flat);
      renderer.setRenderTarget(held);
      uniforms.wasSeen.value.copy(uniforms.isSeen.value);
      return shown.texture;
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
