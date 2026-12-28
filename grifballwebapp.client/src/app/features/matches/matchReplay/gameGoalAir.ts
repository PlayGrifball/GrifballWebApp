import type { Vector3 } from 'three';
import { GameFunction, gameFunction, hash } from './gameBeams';
import { rangeWithRoughness, SMALLEST_START, START_IN_DECAY, UNIT_METERS, withGameAttenuation } from './gameLights';
import { BehindUniforms, SOFT_EDGE_GLSL } from './gameSoftEdges';
import { DEPTH_GLSL, flatCamera } from './gameDepth';

type Three = typeof import('three');
type Texture = InstanceType<Three['Texture']>;
type Triple = [number, number, number];
type Fade = [number, number];

/** Its light on the court (gldf 1906711274). EXACT: strength = its curve x the scale squared, reach = its curve x the scale, dying as the court's own lights do. */
export interface GoalLight { from: number, seconds: number, intensity: GameFunction, range: GameFunction, begins: number, share: number, fade: Fade }
/** The kick to the camera (sefc 1695810265). EXACT: how strong by distance (over the scale), time and angle; the most it moves (units) and turns (radians) the camera each frame, any way. */
export interface GoalShake extends Felt { amount: number }
/** How strongly a camera feels it, from how far off (the most: `distance`), how long after and how far off its aim. */
export interface Felt { seconds: number, distance: number, byDistance: GameFunction, byTime: GameFunction, byAngle: GameFunction }
/** What it does to the whole picture (the same sefc's first part): blurred away from it, and turned toward its color. EXACT, see goalScreen. */
export interface GoalScreen extends Felt { blur: number, replace: number }
/** The dome that bends the picture (prt3 -977981258). EXACT: a bend moves the picture by itself x the lens's length in pixels / the depth (units) / 64. */
export interface GoalWave { radius: number, lifespan: number, near: Fade, far: Fade, edge: Fade, size: GameFunction, scale: GameFunction, alpha: GameFunction, repeat: number, strength: number, depthFade: number, picture: string, mask: string }
/** The glint in the lens (lens 1018824038). EXACT: its rings' sizes, places, brightness and fading. INFERRED: how a ring's brightest part goes white (its tint power). */
export interface GoalFlare { from: number, seconds: number, far: Fade, brightness: GameFunction, rings: { picture: string, radius: number, axis: number, intensity: number, nearMiddle: boolean, modulation: number, power: number }[] }

/** One explosion as these see it: its age and its marker's place, the scene's meters. */
export interface Going { since: number, at: Triple }
const at = (f: GameFunction, x: number): number => gameFunction(f, { age: Math.min(1, Math.max(0, x)), system: 0, random: 0 });
const between = (x: number, from: number, to: number): number => Math.min(1, Math.max(0, (x - from) / (to - from)));

/** The light: there from the start, dark, so no material's shader is made again for it. `perGameValue` is a game light's value in this scene's light. */
export function goalLight(THREE: Three, light: GoalLight, look: { scale: number, unit: number, color: Triple, along: Triple, perGameValue: number }) {
  withGameAttenuation(THREE);
  const { scale, unit, color, along } = look, strongest = Math.max(...color);
  const lamp = new THREE.PointLight(new THREE.Color().setRGB(color[0] / strongest, color[1] / strongest, color[2] / strongest, THREE.LinearSRGBColorSpace), 0, 1, 2);
  lamp.name = 'goal-light';
  return {
    lamp,
    show(now: Going | undefined, eye: Vector3) {
      const age = now ? now.since / light.seconds : 1, reach = age < 1 ? at(light.range, age) * scale : 0;
      lamp.intensity = 0;
      if (!now || reach <= 0.01) return;
      lamp.position.set(...now.at).addScaledVector(new THREE.Vector3(...along), light.from * unit);
      const seen = 1 - between(eye.distanceTo(lamp.position) / unit / scale, light.fade[0], light.fade[1]);
      lamp.intensity = strongest * at(light.intensity, age) * scale * scale * light.share * seen * look.perGameValue * UNIT_METERS * UNIT_METERS;
      lamp.distance = rangeWithRoughness(reach * unit, 0.05);
      lamp.decay = 2 + Math.max(reach * light.begins * unit, SMALLEST_START) / START_IN_DECAY;
    },
  };
}

/** How strongly a camera feels an explosion: 0 to 1. `angle` is how far off the camera's aim it is, radians. */
export function shakeOf(shake: Felt, scale: number, since: number, units: number, angle: number): number {
  const far = units / scale / shake.distance;
  if (since < 0 || since >= shake.seconds || far > 1) return 0;
  return at(shake.byDistance, far) * at(shake.byTime, since / shake.seconds) * at(shake.byAngle, angle / Math.PI);
}

/** The game keeps its bends in 64ths of a pixel. */
const BEND = 1 / 64;
/** Kicks a camera for a frame, any way: moves it (the scene's meters) and turns it (radians). Gives what puts it back as it was. */
export function kickCamera(THREE: Three, camera: InstanceType<Three['Object3D']>, { moves, turns }: { moves: number, turns: number }, nth: number): () => void {
  if (moves <= 0) return () => undefined;
  const position = camera.position.clone(), turned = camera.quaternion.clone();
  const anyWay = (k: number) => new THREE.Vector3().setFromSphericalCoords(1, Math.acos(2 * hash(nth, k) - 1), 2 * Math.PI * hash(nth, k + 1));
  camera.position.addScaledVector(anyWay(0), moves);
  camera.quaternion.premultiply(new THREE.Quaternion().setFromAxisAngle(anyWay(2), turns));
  return () => {
    camera.position.copy(position);
    camera.quaternion.copy(turned);
  };
}

const WAVE_VERTEX = /* glsl */ `
uniform float scaled;
uniform vec2 nearFade, farFade, edgeFade;
varying vec2 vUv;
varying vec3 vView;
varying float vFade, vViewZ;
void main() {
  vUv = uv;
  vec4 view = modelViewMatrix * vec4(position, 1.0), middle = modelViewMatrix * vec4(0.0, 0.0, 0.0, 1.0);
  float depth = abs(middle.z) / scaled, facing = min(abs(dot(normalize(normalMatrix * normal), normalize(middle.xyz))), 1.0);
  vFade = clamp((depth - nearFade.x) / nearFade.y, 0.0, 1.0) * clamp((farFade.x - depth) / farFade.y, 0.0, 1.0) * clamp((90.0 - edgeFade.x - degrees(acos(facing))) / edgeFade.y, 0.0, 1.0);
  vView = view.xyz;
  vViewZ = view.z;
  gl_Position = projectionMatrix * view;
}`;
const WAVE_FRAGMENT = /* glsl */ `
uniform sampler2D seen, bends, mask;
uniform float bend, unitMeters, repeated;
uniform vec2 lens;        // the projection's own two scales: half the lens's length over the picture's width and height
varying vec2 vUv;
varying vec3 vView;
varying float vFade, vViewZ;
${SOFT_EDGE_GLSL}
void main() {
  vec2 n = (texture2D(bends, vUv * repeated).rg * 255.0 - 128.0) / 127.0;
  // The way the picture runs across the dome and up it, as seen
  vec3 px = dFdx(vView), py = dFdy(vView);
  vec2 ux = dFdx(vUv), uy = dFdy(vUv);
  vec3 across = normalize((px * uy.y - py * ux.y) * sign(ux.x * uy.y - uy.x * ux.y) + vec3(1e-9)), down = normalize((py * ux.x - px * uy.x) * sign(ux.x * uy.y - uy.x * ux.y) + vec3(1e-9));
  vec2 push = (across.xy * n.x - down.xy * n.y) * texture2D(mask, vUv).r * vFade * bend * 0.5 * lens * softEdge(vViewZ) / max(-vViewZ / unitMeters, 0.1);
  if (dot(push, push) < 1e-10) discard;
  gl_FragColor = vec4(texture2D(seen, clamp(gl_FragCoord.xy * gameBehindTexel - push, 0.0, 1.0)).rgb, 1.0);
}`;

/** The dome: drawn over the picture so far, which it bends. */
export function goalWave(THREE: Three, wave: GoalWave, look: { scale: number, unit: number }, pictures: { bends: Texture, mask: Texture }, behind: BehindUniforms) {
  const { scale, unit } = look, scene = new THREE.Scene(), ball = new THREE.SphereGeometry(wave.radius, 48, 32), seen = { value: null as Texture | null };
  const pair = (fade: Fade) => ({ value: new THREE.Vector2(...fade) });
  const material = new THREE.ShaderMaterial({
    name: 'goal-wave', vertexShader: WAVE_VERTEX, fragmentShader: WAVE_FRAGMENT, depthTest: false, depthWrite: false,
    uniforms: {
      ...behind, seen, bends: { value: pictures.bends }, mask: { value: pictures.mask }, bend: { value: 0 }, lens: { value: new THREE.Vector2(1, 1) }, unitMeters: { value: unit }, repeated: { value: wave.repeat },
      scaled: { value: scale * unit }, softRange: { value: wave.depthFade * scale * unit }, nearFade: pair(wave.near), farFade: pair(wave.far), edgeFade: pair(wave.edge),
    },
  });
  const dome = new THREE.Mesh(ball, material);
  dome.name = 'goal-wave';
  dome.frustumCulled = false;
  dome.visible = false;
  scene.add(dome);
  return {
    dome,
    any: () => dome.visible,
    show(now: Going | undefined, camera: number) {
      const age = now ? now.since / wave.lifespan : 1, of = (f: GameFunction) => gameFunction(f, { age, system: 0, random: 0, camera });
      dome.visible = age < 1;
      if (!now || age >= 1) return;
      dome.position.set(...now.at);
      dome.scale.setScalar(of(wave.size) * of(wave.scale) * scale * unit);
      material.uniforms['bend'].value = wave.strength * of(wave.alpha) * BEND;
    },
    /** `so` is the picture so far. */
    draw(renderer: { autoClear: boolean, render(scene: unknown, camera: unknown): void }, camera: { projectionMatrix: { elements: number[] } }, so: Texture) {
      seen.value = so;
      material.uniforms['lens'].value.set(camera.projectionMatrix.elements[0], camera.projectionMatrix.elements[5]);
      const clearing = renderer.autoClear;
      renderer.autoClear = false;
      renderer.render(scene, camera);
      renderer.autoClear = clearing;
    },
    dispose() {
      ball.dispose();
      material.dispose();
    },
  };
}

/**
 * The blur (the displacement pass's radial blur, shbc 657998930): six more looks along the way to the middle, the farther from it the
 * longer (blur / 10000 x the pixels to it x the picture's width), up to 0.02 / 0.7 of its width and height together.
 */
const BLUR_FRAGMENT = /* glsl */ `
uniform sampler2D seen;
uniform vec2 middle, gameBehindTexel;   // the middle in pixels, and one over the picture's size
uniform float blur;
void main() {
  vec2 way = blur * 1e-4 * (middle - gl_FragCoord.xy) / gameBehindTexel.x;
  way *= min(1.0, dot(1.0 / gameBehindTexel, vec2(0.02 / 0.7)) / max(length(way), 1e-6)) * 0.7;
  vec3 sum = texture2D(seen, gl_FragCoord.xy * gameBehindTexel).rgb;
  for (int i = 1; i <= 6; i++) sum += texture2D(seen, clamp((gl_FragCoord.xy + way * float(i) / 6.0) * gameBehindTexel, 0.0, 1.0)).rgb;
  gl_FragColor = vec4(sum / 7.0, 1.0);
}`;
/** As far as the game lets the blur's middle be from the picture's corner, in pixels. */
const FARTHEST = 10000;

/** What the explosion does to the whole picture: the blur, drawn over the picture so far, and how much of its color the finished picture takes. */
export function goalScreen(THREE: Three, screen: GoalScreen, look: { scale: number, unit: number }, behind: BehindUniforms) {
  const quad = new THREE.PlaneGeometry(2, 2), scene = new THREE.Scene(), flat = flatCamera(THREE), seen = { value: null as Texture | null };
  const material = new THREE.ShaderMaterial({
    name: 'goal-blur', vertexShader: 'void main() { gl_Position = vec4(position.xy, 0.0, 1.0); }', fragmentShader: BLUR_FRAGMENT, depthTest: false, depthWrite: false,
    uniforms: { gameBehindTexel: behind.gameBehindTexel, seen, middle: { value: new THREE.Vector2() }, blur: { value: 0 } },
  });
  const mesh = new THREE.Mesh(quad, material);
  mesh.name = 'goal-blur';
  mesh.frustumCulled = false;
  scene.add(mesh);
  return {
    material,
    any: () => material.uniforms['blur'].value !== 0,
    /** Seen from `camera` (its matrices as drawn): how far the picture goes to the explosion's color, 0 to 1. */
    show(now: Going | undefined, camera: InstanceType<Three['Camera']>): number {
      const eye = new THREE.Vector3().setFromMatrixPosition(camera.matrixWorld), aim = camera.getWorldDirection(new THREE.Vector3());
      const to = new THREE.Vector3(...now?.at ?? [0, 0, 0]).sub(eye), felt = now ? shakeOf(screen, look.scale, now.since, to.length() / look.unit, to.angleTo(aim)) : 0;
      // One behind the camera draws the picture in toward it instead
      const side = to.dot(aim) < 0 ? -1 : 1, { middle, blur } = material.uniforms, { x, y } = behind.gameBehindTexel.value;
      blur.value = felt * screen.blur * side;
      const there = eye.addScaledVector(to.normalize(), side).project(camera);
      const at = (middle.value as InstanceType<Three['Vector2']>).set((there.x + 1) / 2 / x, (there.y + 1) / 2 / y);
      at.clampLength(0, FARTHEST);
      return felt * screen.replace;
    },
    /** `so` is the picture so far. */
    draw(renderer: { autoClear: boolean, render(scene: unknown, camera: unknown): void }, so: Texture) {
      seen.value = so;
      const clearing = renderer.autoClear;
      renderer.autoClear = false;
      renderer.render(scene, flat);
      renderer.autoClear = clearing;
    },
    dispose() {
      quad.dispose();
      material.dispose();
    },
  };
}

const RING_VERTEX = /* glsl */ `
${DEPTH_GLSL}
uniform sampler2D gameBehind;
uniform mat4 gameBehindInverse;
uniform float gameBehindSeen, radius, axis, hidden, nearMiddle;
uniform vec2 farFade;       // from where it goes, and where it is gone: meters
varying vec2 vUv;
varying float vBright;
void main() {
  vec4 view = viewMatrix * vec4(modelMatrix[3].xyz, 1.0), clip = projectionMatrix * view;
  vec2 screen = clip.xy / clip.w;
  float open = view.z < 0.0 ? 1.0 : 0.0;
  if (gameBehindSeen > 0.5 && open > 0.5) {
    // How much of its middle nothing stands before
    float free = 0.0;
    for (int i = 0; i < 9; i++) {
      vec4 there = projectionMatrix * (view + vec4(float(i / 3 - 1), float(i - i / 3 * 3 - 1), 0.0, 0.0) * hidden);
      vec2 uv = there.xy / there.w * 0.5 + 0.5;
      float depth = texture2D(gameBehind, uv).r;
      vec4 behind = gameBehindInverse * vec4(uv * 2.0 - 1.0, DEPTH_IN_CLIP(depth), 1.0);
      if (all(equal(uv, clamp(uv, 0.0, 1.0))) && (DEPTH_EMPTY(depth) || behind.z / behind.w <= view.z + 0.05)) free += 1.0;
    }
    open = free / 9.0;
  }
  vBright = open * clamp((farFade.y + view.z) / (farFade.y - farFade.x), 0.0, 1.0) * mix(1.0, 1.0 - min(length(screen) / 1.41421356, 1.0), nearMiddle);
  float turn = atan(view.y, view.x);
  view.xy = view.xy * (1.0 - 2.0 * axis) + mat2(cos(turn), sin(turn), -sin(turn), cos(turn)) * position.xy * radius;
  vUv = vec2(0.5 + position.x * 0.5, 0.5 - position.y * 0.5);
  gl_Position = projectionMatrix * view;
  if (vBright <= 0.0) gl_Position = vec4(0.0, 0.0, 2.0, 0.0);
}`;
const RING_FRAGMENT = /* glsl */ `
uniform sampler2D ring;
uniform vec3 tint;
uniform float bright, modulation, power;
varying vec2 vUv;
varying float vBright;
void main() {
  vec3 color = texture2D(ring, vUv).rgb;
  gl_FragColor = vec4(color * mix(tint, vec3(1.0), modulation * pow(color.g, power)) * bright * vBright, 1.0);
}`;

/** The rings a lens shows of the flash, each turned from the middle of the picture. */
export function goalFlare(THREE: Three, flare: GoalFlare, look: { scale: number, unit: number, color: Triple, along: Triple }, picture: (id: string) => Texture, behind: BehindUniforms) {
  const { scale, unit } = look, quad = new THREE.PlaneGeometry(2, 2), group = new THREE.Group();
  group.name = 'goal-flare';
  const rings = flare.rings.map(ring => {
    const material = new THREE.ShaderMaterial({
      name: 'goal-flare', vertexShader: RING_VERTEX, fragmentShader: RING_FRAGMENT, transparent: true, depthTest: false, depthWrite: false, blending: THREE.CustomBlending, blendSrc: THREE.OneFactor, blendDst: THREE.OneFactor,
      uniforms: {
        ...behind, ring: { value: picture(ring.picture) }, tint: { value: new THREE.Vector3(...look.color) }, bright: { value: 0 }, modulation: { value: ring.modulation }, power: { value: ring.power },
        radius: { value: ring.radius * scale * unit }, axis: { value: ring.axis }, nearMiddle: { value: ring.nearMiddle ? 1 : 0 }, hidden: { value: 0.25 * scale * unit },
        farFade: { value: new THREE.Vector2(flare.far[0] * scale * unit, flare.far[1] * scale * unit) },
      },
    });
    const mesh = new THREE.Mesh(quad, material);
    mesh.name = 'goal-flare';
    mesh.frustumCulled = false;
    mesh.renderOrder = 40;
    group.add(mesh);
    return { ring, material };
  });
  group.visible = false;
  return {
    group,
    show(now: Going | undefined) {
      const bright = now && now.since < flare.seconds ? at(flare.brightness, now.since / flare.seconds) : 0;
      group.visible = bright > 0;
      if (!now || bright <= 0) return;
      group.position.set(...now.at).addScaledVector(new THREE.Vector3(...look.along), flare.from * unit);
      for (const { ring, material } of rings) material.uniforms['bright'].value = ring.intensity * bright;
    },
    dispose() {
      quad.dispose();
      for (const { material } of rings) material.dispose();
    },
  };
}
