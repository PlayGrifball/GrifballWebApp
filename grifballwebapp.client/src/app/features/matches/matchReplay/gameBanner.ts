/**
 * A map's team banners (the Forge object "Team Banner"; Sigma Stadium has one beside each team's score on its
 * scoreboard): the panel in the team's color and the team's emblem over it. The object's model has neither. The game
 * plays an effect there, two flat sprites that never move, over the model's own black film; the render service reads
 * them (its banners.py says which numbers are the game's and what is inferred) and gives them in the court's file as
 * `environment.teamBanner` (how one is drawn) and `environment.teamBanners` (where each is, and whose).
 *
 * EXACT (the particles' pixel shaders): the light of a sprite is
 *   palette(picture red, row) [through its black, mid and white points] x tint x intensity,
 * added to the scene by its alpha: the stripes' red, softly cut at the white point.
 * REDUCED: the emblem's small jitter and the glitch at a change of team are not drawn, and the model's thin edge lights
 * go with its film, which this draws with the panel's own picture (the file has it as one flat gray).
 */
import { placeOf } from './gameScoreboard';

type Three = typeof import('three');
type Texture = InstanceType<Three['Texture']>;
type Object3D = InstanceType<Three['Object3D']>;
type Mesh = InstanceType<Three['Mesh']>;
type Camera = InstanceType<Three['Camera']>;
type Triple = [number, number, number];
type Range = [number, number];

/** A sprite of the banner: sizes and distances in the game's units. */
export interface BannerSprite {
  /** Half its width and half its height. */
  size: Range;
  tint: 'team' | 'white';
  /** How often the stripes repeat across and down it. */
  stripes: Range;
  /** The points its color's brightness goes through, or null for none. */
  levels: { black: number, mid: number, white: number } | null;
  /** Its strength at no brightness and at full; the camera's distance over `cameraRange` adds up to 1. */
  intensity: Range;
  /** Its alpha's white point from the near end of `cameraRange` to the far one. */
  whitePoint: Range;
  cameraRange: Range;
  /** How many times a second the palette's rows run by. */
  paletteRate: number;
}

/** Where a banner's effect stands (the file's axes and meters), its place in the map and its team (null: none). */
export interface PlacedBanner { place: number, team: number | null, position: Triple, up: Triple, forward: Triple }

export interface GameBanners {
  unitMeters: number;
  sizeScale: number;
  brightness: number;
  panel: BannerSprite;
  emblem: BannerSprite;
  teamColors: Record<string, Triple>;
  pictures: { panel: { uri: string }, stripes: { uri: string }, palette: { uri: string }, emblems: { uri: string, columns: number, rows: number, neutral: number } };
  placed: PlacedBanner[];
}

const record = (v: unknown): Record<string, unknown> => (v !== null && typeof v === 'object' ? v as Record<string, unknown> : {});
const finite = (v: unknown): v is number => typeof v === 'number' && Number.isFinite(v);
const numbers = (v: unknown, count: number): boolean => Array.isArray(v) && v.length === count && v.every(finite);
const positive = (v: unknown): v is number => finite(v) && v > 0;
const picture = (v: unknown): boolean => typeof record(v)['uri'] === 'string';

const sprite = (v: unknown): boolean => {
  const s = record(v), levels = s['levels'];
  const points = record(levels);
  return ['size', 'stripes', 'intensity', 'whitePoint', 'cameraRange'].every(name => numbers(s[name], 2)) && finite(s['paletteRate'])
    && (levels === null || ['black', 'mid', 'white'].every(name => finite(points[name])));
};
const isPlaced = (v: unknown): v is PlacedBanner => {
  const p = record(v);
  return finite(p['place']) && (p['team'] === null || finite(p['team'])) && ['position', 'up', 'forward'].every(name => numbers(p[name], 3));
};

/** The banners of a court's file, or null when it has none, or does not say how one is drawn. */
export function readGameBanners(environment: unknown): GameBanners | null {
  const raw = record(environment), banner = record(raw['teamBanner']), pictures = record(banner['pictures']), emblems = record(pictures['emblems']);
  const placed = (Array.isArray(raw['teamBanners']) ? raw['teamBanners'] : []).filter(isPlaced);
  const drawn = positive(banner['unitMeters']) && positive(banner['sizeScale']) && finite(banner['brightness']) && sprite(banner['panel']) && sprite(banner['emblem'])
    && Object.values(record(banner['teamColors'])).every(color => numbers(color, 3)) && ['panel', 'stripes', 'palette', 'emblems'].every(name => picture(pictures[name]))
    && ['columns', 'rows', 'neutral'].every(name => finite(emblems[name]));
  return drawn && placed.length > 0 ? { ...banner as unknown as GameBanners, placed } : null;
}

/** The cell of the emblems' picture that is a team's: its column and row. A team with none of its own, or no team, has the neutral one. */
export function emblemCell(emblems: GameBanners['pictures']['emblems'], team: number | null): [number, number] {
  const n = team !== null && Number.isInteger(team) && team >= 0 && team < emblems.neutral ? team : emblems.neutral;
  return [n % emblems.columns, Math.floor(n / emblems.columns)];
}

/** A sprite's strength and its alpha's white point, seen from `distance` units away. */
export function spriteLight(drawn: BannerSprite, brightness: number, distance: number): { intensity: number, white: number } {
  const [near, far] = drawn.cameraRange;
  const away = Math.min(1, Math.max(0, (distance - near) / Math.max(far - near, 1e-6)));
  const between = ([a, b]: Range, t: number) => a + (b - a) * t;
  return { intensity: between(drawn.intensity, brightness) + away, white: between(drawn.whitePoint, away) };
}

const VERTEX = /* glsl */ `
varying vec2 vUv;
void main() {
  // The pictures' first row is their top
  vUv = vec2(uv.x, 1.0 - uv.y);
  gl_Position = projectionMatrix * modelViewMatrix * vec4(position, 1.0);
}`;

/** The model's film: black, as solid as the panel's picture. */
const FILM = /* glsl */ `
uniform sampler2D picture;
varying vec2 vUv;
void main() { gl_FragColor = vec4(0.0, 0.0, 0.0, texture2D(picture, vUv).r); }`;

export const BANNER_FRAGMENT = /* glsl */ `
uniform sampler2D picture, stripes, palette;
uniform vec4 cell;      // the picture's part: its corner and its size
uniform vec2 repeat;    // the stripes'
uniform vec3 tint;      // the color x the intensity
uniform vec4 levels;    // black, mid, white, and whether there are any
uniform float row, white;
varying vec2 vUv;
void main() {
  vec3 color = texture2D(palette, vec2(texture2D(picture, cell.xy + vUv * cell.zw).r, row)).rgb;
  if (levels.w > 0.5) {
    float light = dot(color, vec3(0.2125, 0.7154, 0.0721));
    float upper = step(levels.y, light);
    float from = mix(levels.x, levels.y, upper), over = max(mix(levels.y, levels.z, upper) - from, 0.0001);
    color *= light > 0.0 ? (0.5 * clamp((light - from) / over, 0.0, 1.0) + 0.5 * upper) / light : 1.0;
  }
  float alpha = texture2D(stripes, vUv * repeat).r, middle = white * 0.5;
  alpha = alpha > middle ? 1.0 - clamp(white - alpha, 0.0, 1.0) : clamp(alpha / middle, 0.0, 1.0) * (1.0 - white + middle);
  gl_FragColor = vec4(color * tint, alpha);
}`;

/** The see-through meshes of a banner's own model (its film and edge lights), which the effect here stands in for. */
function films(court: Object3D, places: ReadonlySet<number>): Mesh[] {
  const found: Mesh[] = [];
  court.traverse(node => {
    const place = placeOf(node);
    if (place === null || !places.has(place)) return;
    node.traverse(part => {
      const mesh = part as Mesh;
      if (mesh.isMesh && [mesh.material].flat().every(material => material.transparent)) found.push(mesh);
    });
  });
  return found;
}

/**
 * The map's banners, for the court's model (`court`, whose own films are not drawn meanwhile): add `group` to it. Its
 * light is in the game's units, as the other effects' is. `clock` in seconds.
 */
export function gameBanners(THREE: Three, banners: GameBanners, court: Object3D, load: (url: string) => Texture, clock: () => number = () => performance.now() / 1000) {
  const group = new THREE.Group();
  group.name = 'game-banners';
  const quad = new THREE.PlaneGeometry(2, 2);
  const made: { dispose(): void }[] = [quad];
  const opened = (url: string, repeated = false) => {
    const texture = load(url);
    texture.flipY = false;
    texture.colorSpace = THREE.SRGBColorSpace;
    if (repeated) texture.wrapS = texture.wrapT = THREE.RepeatWrapping;
    made.push(texture);
    return texture;
  };
  const { pictures, unitMeters, sizeScale } = banners;
  const panel = opened(pictures.panel.uri), emblems = opened(pictures.emblems.uri), stripes = opened(pictures.stripes.uri, true), palette = opened(pictures.palette.uri);
  const eye = new THREE.Vector3(), at = new THREE.Vector3();

  const quadOf = (name: string, material: InstanceType<Three['ShaderMaterial']>, size: Range, order: number) => {
    const mesh = new THREE.Mesh(quad, material);
    mesh.name = name;
    mesh.scale.set(size[0] * sizeScale * unitMeters, size[1] * sizeScale * unitMeters, 1);
    mesh.renderOrder = order;
    // Each over the one before it, and all just over the board they hang on (the game moves its sprites 0.02 units toward the camera)
    mesh.position.z = 0.02 * unitMeters * order / 3;
    made.push(material);
    return mesh;
  };
  const spriteOf = (name: string, drawn: BannerSprite, texture: Texture, cell: number[], color: Triple, order: number) => {
    const uniforms = {
      picture: { value: texture }, stripes: { value: stripes }, palette: { value: palette }, cell: { value: new THREE.Vector4(...cell) },
      repeat: { value: new THREE.Vector2(...drawn.stripes) }, tint: { value: new THREE.Vector3() }, row: { value: 0 }, white: { value: 1 },
      levels: { value: drawn.levels ? new THREE.Vector4(drawn.levels.black, drawn.levels.mid, drawn.levels.white, 1) : new THREE.Vector4(0, 0, 0, 0) },
    };
    const mesh = quadOf(name, new THREE.ShaderMaterial({
      vertexShader: VERTEX, fragmentShader: BANNER_FRAGMENT, uniforms, transparent: true, depthWrite: false, side: THREE.DoubleSide,
      blending: THREE.CustomBlending, blendSrc: THREE.SrcAlphaFactor, blendDst: THREE.OneFactor,
    }), drawn.size, order);
    mesh.onBeforeRender = (_renderer, _scene, camera: Camera) => {
      const light = spriteLight(drawn, banners.brightness, camera.getWorldPosition(eye).distanceTo(mesh.getWorldPosition(at)) / unitMeters);
      uniforms.tint.value.set(...color).multiplyScalar(light.intensity);
      uniforms.white.value = light.white;
      uniforms.row.value = (clock() * drawn.paletteRate) % 1;
    };
    return mesh;
  };

  for (const banner of banners.placed) {
    const frame = new THREE.Group();
    frame.name = `game-banner-${banner.place}`;
    // The sprites lie across the way it faces, upright as it is
    const out = new THREE.Vector3(...banner.forward).normalize(), up = new THREE.Vector3(...banner.up).normalize();
    frame.quaternion.setFromRotationMatrix(new THREE.Matrix4().makeBasis(new THREE.Vector3().crossVectors(up, out), up, out));
    frame.position.set(...banner.position);
    const [column, row] = emblemCell(pictures.emblems, banner.team), across = 1 / pictures.emblems.columns, down = 1 / pictures.emblems.rows;
    const film = new THREE.ShaderMaterial({ vertexShader: VERTEX, fragmentShader: FILM, uniforms: { picture: { value: panel } }, transparent: true, depthWrite: false, side: THREE.DoubleSide });
    frame.add(
      quadOf('film', film, banners.panel.size, 1),
      spriteOf('panel', banners.panel, panel, [0, 0, 1, 1], banners.teamColors[String(banner.team)] ?? [1, 1, 1], 2),
      spriteOf('emblem', banners.emblem, emblems, [column * across, row * down, across, down], [1, 1, 1], 3),
    );
    group.add(frame);
  }

  const hidden = films(court, new Set(banners.placed.map(banner => banner.place))).map(mesh => ({ mesh, shown: mesh.layers.mask }));
  for (const { mesh } of hidden) mesh.layers.disableAll();
  return {
    group,
    dispose: () => {
      for (const { mesh, shown } of hidden) mesh.layers.mask = shown;
      for (const thing of made) thing.dispose();
    },
  };
}
