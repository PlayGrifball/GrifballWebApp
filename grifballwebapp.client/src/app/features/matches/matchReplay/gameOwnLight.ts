/**
 * Light of the visitor's own on the real court, in place of the game's: where the sun stands, how strong it and the sky are, and the sun's color, as the
 * match's Blender file has them ("Light" in its Match panel: the same three ready-made ones, and its sun turned the same way round). The court is lit by its
 * sun as it is drawn, so its shadows, its sky and its haze go with it; what the map baked (the light its surroundings bounce) is dimmed with the sun, not
 * worked out again for another place of it.
 */
type Three = typeof import('three');
type Vector3 = InstanceType<Three['Vector3']>;
type Uniforms = Record<string, { value: unknown }>;

/** Degrees; strengths are times the game's own. */
export interface OwnLight {
  /** The way round to the sun, and its height over the horizon. */
  turn: number,
  height: number,
  /** How strong the sun is, and the sky. */
  sun: number,
  sky: number,
  /** The sun's color, as CSS has it. */
  color: string,
}
export type LightName = 'game' | 'day' | 'sunset' | 'night';

/** The ready-made ones: the turns, heights and colors are the Blender file's (match_play.py's LIGHTS), the strengths ours, by eye. */
export const ownLights: Record<Exclude<LightName, 'game'>, OwnLight> = {
  day: { turn: 210, height: 55, sun: 1, sky: 1, color: '#fff9f0' },
  sunset: { turn: 285, height: 7, sun: 1, sky: 0.8, color: '#ffbc81' },
  night: { turn: 210, height: 50, sun: 0.07, sky: 0.06, color: '#bcd3ff' },
};

/** How far each of its numbers may be set: from, to and by how much at a time. */
export const lightRanges = {
  turn: { from: 0, to: 360, step: 5 },
  height: { from: 2, to: 90, step: 1 },
  sun: { from: 0, to: 3, step: 0.05 },
  sky: { from: 0, to: 3, step: 0.05 },
} as const;

/** The way to the sun in the scene's axes (y up), a unit vector. */
export function wayToSun({ turn, height }: Pick<OwnLight, 'turn' | 'height'>): [number, number, number] {
  const [t, h] = [turn, height].map(v => v * Math.PI / 180);
  return [Math.cos(t) * Math.cos(h), Math.sin(h), -Math.sin(t) * Math.cos(h)];
}

/** The game's axes (z up) of a way in the scene's: the other way round of gameSky.ts's sunInScene. */
const inGame = ([x, y, z]: readonly number[]): [number, number, number] => [-z, -x, y];

/** The sky's strengths, by the uniform that has each: a number, a color, or a list of colors. */
const SKY = ['rayleighStrength'] as const;
const AMBIENT = ['gameSkyUp', 'gameSkyXPositive', 'gameSkyXNegative', 'gameSkyYPositive', 'gameSkyYNegative'] as const;

/** What of a court's look follows its sun and its sky. */
export interface LightParts {
  /** The court's sun, and the place it shines on. */
  sun: { position: Vector3, color: InstanceType<Three['Color']>, intensity: number },
  middle: Vector3,
  /** What stands in for it over the view: its cascades, where there are any. */
  cascades: { lightDirection: Vector3, lights: readonly { color: InstanceType<Three['Color']>, intensity: number }[] } | null,
  /** The way to it that the rays over the picture go by. */
  rays: Vector3,
  /** The sky's uniforms, the sky light's and the fog's. */
  sky: Uniforms,
  ambient: Uniforms | null,
  fog: Uniforms | null,
  /** Shows the level's cloud shadows or not: they lie by the game's own sun. */
  clouds: ((shown: boolean) => void) | null,
  /** The scene whose surroundings are mirrored. */
  scene: { environmentIntensity: number },
}

/** Under this height (degrees) the sun begins to give the sky's light its color, and at the horizon it has given it so much of it: ours, by eye (cliffs hide a low sun from the court). */
const LOW = 25;
const TAKES = 0.6;

/** Something the light has set, as the game has it: `times` gives it so many times as strong, in a color where it has one. */
type Strength = (times: number, color?: InstanceType<Three['Color']>) => void;

function strengths(THREE: Three, uniforms: Uniforms | null, names: readonly string[]): Strength {
  const found = names.flatMap(name => {
    const value = uniforms?.[name]?.value;
    if (typeof value === 'number') return [(times: number) => { uniforms![name].value = value * times; }];
    return [value].flat().filter(one => one instanceof THREE.Vector3).map(one => {
      const own = one.clone();
      return (times: number, color?: InstanceType<Three['Color']>) => {
        one.copy(own).multiplyScalar(times);
        if (color) one.set(one.x * color.r, one.y * color.g, one.z * color.b);
      };
    });
  });
  return (times, color) => { for (const set of found) set(times, color); };
}

/**
 * A court's light, to be exchanged for one's own (null: the game's again). To be made once the court is lit; `bounced` is told of the light its probes hold
 * once that has come.
 */
export function lightSwitch(THREE: Three, parts: LightParts) {
  const { sun, middle, cascades, rays, scene } = parts;
  const game = {
    way: sun.position.clone().sub(middle).normalize(), away: sun.position.distanceTo(middle), color: sun.color.clone(), intensity: sun.intensity,
    surroundings: scene.environmentIntensity,
  };
  const skies = [strengths(THREE, parts.sky, SKY), strengths(THREE, parts.ambient, AMBIENT), strengths(THREE, parts.fog, ['gameFogVolumeSky'])];
  const suns = [strengths(THREE, parts.fog, ['gameFogVolumeSun'])];
  // The haze's own light: its Rayleigh and Mie strengths, the second and third of four
  const haze = parts.fog?.['gameFogB']?.value as InstanceType<Three['Vector4']> | undefined, hazy = haze?.clone();
  const discs = parts.sky['sun']?.value as Vector3 | undefined, disc = discs?.clone();
  let now: OwnLight | null = null;

  const apply = () => {
    const [own, strong] = [now ?? { sun: 1, sky: 1 }, now?.sun ?? 1];
    const way = now ? new THREE.Vector3(...wayToSun(now)) : game.way;
    sun.position.copy(way).multiplyScalar(game.away).add(middle);
    sun.intensity = game.intensity * strong;
    if (now) {
      // As bright as the game's, in a color of its own
      const most = Math.max(game.color.r, game.color.g, game.color.b);
      sun.color.set(now.color).multiplyScalar(most);
    } else sun.color.copy(game.color);
    if (cascades) {
      cascades.lightDirection.copy(way).negate();
      for (const light of cascades.lights) {
        light.color.copy(sun.color);
        light.intensity = sun.intensity;
      }
    }
    rays.copy(way);
    if (discs && disc) discs.copy(now ? new THREE.Vector3(...inGame(way.toArray())) : disc);
    const evening = now ? new THREE.Color(1, 1, 1).lerp(new THREE.Color(now.color), TAKES * Math.max(0, 1 - now.height / LOW)) : undefined;
    for (const set of skies) set(own.sky, evening);
    for (const set of suns) set(own.sun);
    if (haze && hazy) haze.set(hazy.x, hazy.y * own.sky, hazy.z * own.sky, hazy.w);
    scene.environmentIntensity = game.surroundings * own.sky;
    parts.clouds?.(now === null);
  };
  return {
    set(light: OwnLight | null) {
      now = light;
      apply();
    },
    bounced(uniforms: Uniforms) {
      suns.push(strengths(THREE, uniforms, ['gameProbeTint']));
      apply();
    },
  };
}
export type LightSwitch = ReturnType<typeof lightSwitch>;
