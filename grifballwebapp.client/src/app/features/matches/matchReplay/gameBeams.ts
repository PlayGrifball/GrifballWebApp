/**
 * The beams the Forge "Forerunner Beacon Flare Large" shoots into the sky from the towers maps build, drawn as the
 * game's tracer draws them: the render service gives each beacon's place on the map (environment.beacons) and the
 * tracer's own numbers and pictures (environment.beam, from tracer -1175966207 of effect -465505411; see its README,
 * "Tower beams").
 *
 * Exact, from the tracer's tag: its pictures (the streak in the texture's alpha, the glow), the texture's tiling along
 * its length and its scrolling, its intensity, and its blending (added, times its alpha); a tracer's profile faces the
 * camera, so it is drawn as a ribbon turned to the camera round its upward line.
 *
 * FITTED to the game's pictures of a court (the hero picture, both towers, measured through the same camera): the tag's
 * numbers do not give what the game shows (its profile is 0.24 m across and its tip rises about 86 m; the game's column
 * is about 2 m across and 49 m long, with a white ball just above its end, not at its foot). So BEAM_LENGTH,
 * BEAM_WIDTH, GLOW_SIZE and GLOW_ABOVE are the picture's, BEAM_COLOR its light cyan (every colour in the effect is
 * white; the Forge object's default colours are only named) and BEAM_EXPOSURE its brightness through the game's display.
 */
type Three = typeof import('three');
type Object3D = InstanceType<Three['Object3D']>;
type Texture = InstanceType<Three['Texture']>;

/** FITTED to the game's pictures of a court: the beam's light blue, and its brightness through the game's display. */
export const BEAM_COLOR = [0.55, 0.85, 1.0] as const;
export const GLOW_COLOR = [1.0, 1.0, 1.0] as const;
export const BEAM_EXPOSURE = 0.02;
/** FITTED (see the top), meters. */
export const BEAM_LENGTH = 49;
export const BEAM_WIDTH = 8;
export const GLOW_SIZE = 10;
export const GLOW_ABOVE = 6;

/** A beam's look, from the court's environment. */
export interface GameBeam {
  sides: number;
  /** Meters across. */
  width: number;
  /** Meters up. */
  length: number;
  intensity: number;
  /** Repeats a meter along the length, and across. */
  tiling: [number, number];
  /** The texture's scrolling a second. */
  scrolling: [number, number];
  texture: string;
  glow: { size: number, intensity: number, texture: string } | null;
  /** Where each beam starts, in the court file's axes and meters. */
  beacons: [number, number, number][];
}

const record = (v: unknown): Record<string, unknown> => (v !== null && typeof v === 'object' ? v as Record<string, unknown> : {});
const positive = (v: unknown): v is number => typeof v === 'number' && Number.isFinite(v) && v > 0;
const finite = (v: unknown): v is number => typeof v === 'number' && Number.isFinite(v);
const pair = (v: unknown): [number, number] | null => (Array.isArray(v) && v.length === 2 && v.every(finite) ? [v[0], v[1]] : null);
const picture = (v: unknown): v is string => typeof v === 'string' && v.startsWith('data:image/png;base64,');

/** The beams from a court's environment (scene.extras.environment): null without the level's beam or the map's beacons. */
export function readGameBeams(raw: unknown): GameBeam | null {
  const environment = record(raw);
  const beam = record(environment['beam']);
  const beacons = (Array.isArray(environment['beacons']) ? environment['beacons'] : [])
    .map(b => record(b)['position'])
    .filter((p): p is [number, number, number] => Array.isArray(p) && p.length === 3 && p.every(finite));
  const tiling = pair(beam['uvTiling']), scrolling = pair(beam['uvScrolling']);
  const { sides, profileSize, length, intensity, texture } = beam;
  if (beacons.length === 0 || !positive(sides) || !positive(profileSize) || !positive(length) || !positive(intensity) || !tiling || !scrolling || !picture(texture)) return null;
  const glow = record(beam['glow']);
  return {
    sides: Math.round(sides), width: profileSize, length, intensity, tiling, scrolling, texture, beacons,
    glow: positive(glow['size']) && positive(glow['intensity']) && picture(beam['glowTexture']) ? { size: glow['size'], intensity: glow['intensity'], texture: beam['glowTexture'] } : null,
  };
}

const VERTEX = /* glsl */ `
varying vec2 vUv;
void main() {
  vUv = uv;
  gl_Position = projectionMatrix * modelViewMatrix * vec4(position, 1.0);
}`;

/** The tracer: its texture along it (tiled, scrolling), added times its alpha, in its colour at its intensity. */
export const BEAM_FRAGMENT = /* glsl */ `
varying vec2 vUv;
uniform sampler2D picture;
uniform vec3 color;
uniform float intensity, time, lengthMeters;
uniform vec2 tiling, scrolling;
void main() {
  vec2 at = vec2(vUv.x * lengthMeters * tiling.x, vUv.y * tiling.y) + scrolling * time;
  vec4 texel = texture2D(picture, at);
  gl_FragColor = vec4(color * intensity * texel.rgb * texel.a, 1.0);
}`;

/**
 * The beams of a court, as one group to add to its model (their places are in its file's axes): a tracer of `sides`
 * flat faces round each beacon's upward line, and a glow ball above its end. `exposure` multiplies their light
 * (BEAM_EXPOSURE); `clock` gives seconds for the scrolling. Release with dispose.
 */
export function gameBeams(THREE: Three, beam: GameBeam, load: (url: string) => Texture, clock: () => number = () => performance.now() / 1000, exposure = BEAM_EXPOSURE) {
  const group = new THREE.Group();
  group.name = 'game-beams';
  const color = new THREE.Color(...BEAM_COLOR);
  const picture = load(beam.texture);
  picture.wrapS = picture.wrapT = THREE.RepeatWrapping;
  const time = { value: clock() };
  const additive = { transparent: true, depthWrite: false, blending: THREE.AdditiveBlending, side: THREE.DoubleSide } as const;
  const material = new THREE.ShaderMaterial({
    vertexShader: VERTEX, fragmentShader: BEAM_FRAGMENT, ...additive,
    uniforms: {
      picture: { value: picture }, color: { value: color }, intensity: { value: beam.intensity * exposure }, time,
      lengthMeters: { value: BEAM_LENGTH }, tiling: { value: new THREE.Vector2(...beam.tiling) }, scrolling: { value: new THREE.Vector2(...beam.scrolling) },
    },
  });
  // A ribbon up from the beacon, its texture's u along it and v across it
  const tube = new THREE.PlaneGeometry(BEAM_WIDTH, BEAM_LENGTH);
  tube.translate(0, BEAM_LENGTH / 2, 0);
  const uv = tube.getAttribute('uv');
  const position = tube.getAttribute('position');
  for (let i = 0; i < uv.count; i++) uv.setXY(i, position.getY(i) / BEAM_LENGTH, position.getX(i) / BEAM_WIDTH + 0.5);
  const glowPicture = beam.glow ? load(beam.glow.texture) : null;
  // The glow: a sprite (always facing the camera, as the generator's quads do), its grey picture added in its colour
  const glowMaterial = beam.glow && glowPicture
    ? new THREE.SpriteMaterial({ map: glowPicture, color: new THREE.Color(...GLOW_COLOR).multiplyScalar(beam.glow.intensity * exposure), transparent: true, depthWrite: false, blending: THREE.AdditiveBlending })
    : null;
  const at = new THREE.Vector3();
  for (const [x, y, z] of beam.beacons) {
    const mesh = new THREE.Mesh(tube, material);
    mesh.position.set(x, y, z);
    mesh.frustumCulled = false;
    // Turned round its upward line to face the camera, as a tracer's profile does
    mesh.onBeforeRender = (_renderer, _scene, camera) => {
      time.value = clock();
      mesh.rotation.set(0, Math.atan2(camera.position.x - mesh.getWorldPosition(at).x, camera.position.z - at.z), 0);
      mesh.updateMatrixWorld();
    };
    group.add(mesh);
    if (glowMaterial) {
      const glow = new THREE.Sprite(glowMaterial);
      glow.position.set(x, y + BEAM_LENGTH + GLOW_ABOVE, z);
      glow.scale.setScalar(GLOW_SIZE);
      group.add(glow);
    }
  }
  return {
    group,
    dispose: () => {
      tube.dispose();
      material.dispose();
      glowMaterial?.dispose();
      picture.dispose();
      glowPicture?.dispose();
    },
  };
}
