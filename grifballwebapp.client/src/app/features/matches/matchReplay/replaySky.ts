import { inScene, readGameSky } from './gameSky';

type Three = typeof import('three');
type Color = InstanceType<Three['Color']>;
type Texture = InstanceType<Three['Texture']>;

/** Three numbers: a color (linear, 0 to 1 and above for light) or a direction. */
export type Triple3 = readonly [number, number, number];

/**
 * What a court's file says of the level's light (`scene.extras.environment` of the render service's GLB), after the
 * checks of readEnvironment: every field that was missing or not usable is left out.
 *
 * NOTE: for the maps shown now these values come from the level template's placeholder light probe (the file says
 * `source: "level-template-probe"`): a dusk sky with a low orange sun, not the game's own daylight sky. The owner knows
 * and wants them applied anyway; the constants below are the knobs for tuning the look. The way to the sun alone is not
 * the probe's when the file carries the game's sky (its dws): the map turns its sun (Sigma Stadium's is 55 degrees up, its
 * level's 18.5), and the shadows and the light come from there on every device (readGameSky, exact).
 */
export interface CourtEnvironment {
  /** The sky's colors: both or neither (one known alone stands for both). */
  zenith?: Triple3;
  horizon?: Triple3;
  sun?: { direction: Triple3, color?: Triple3, intensity?: number };
  ambient?: Triple3;
}

/** The sun's light is the probe's brightness in units nobody knows: kept between these (the scene's old sun was 0.9). */
export const SUN_INTENSITY_MIN = 0.6;
export const SUN_INTENSITY_MAX = 1.6;
/** The sun's strength when the file gives none. */
export const SUN_INTENSITY_DEFAULT = 0.9;
/** The probe's sun is low; not lower than this above the horizon (sine of the angle), or the floor would get no light at all. */
export const SUN_LOWEST = 0.35;
/** How far (meters, in spans of the court) from the court's middle the sun's light is placed. */
export const SUN_DISTANCE_SPANS = 1;
/** How much of the sky's horizon color is mixed into the hemisphere light's white (its upper half), 0 to 1. */
export const SKY_TINT = 0.3;
/** How much of the file's `ambient` color is mixed into the hemisphere light's ground color, 0 to 1. */
export const GROUND_TINT = 0.5;
/** The hemisphere light's colors without an environment (what the court always had), and its strength. */
export const HEMISPHERE_SKY = 0xffffff;
export const HEMISPHERE_GROUND = 0x202830;
export const HEMISPHERE_INTENSITY = 1.1;
/** The background's height in pixels (it is a vertical gradient, one pixel wide), and where the horizon is in it, from the top (0 to 1). */
export const SKY_HEIGHT = 128;
export const SKY_HORIZON_AT = 0.5;

/** A color of three finite numbers, or nothing. */
const triple = (raw: unknown): Triple3 | undefined =>
  Array.isArray(raw) && raw.length === 3 && raw.every(n => typeof n === 'number' && Number.isFinite(n)) ? [raw[0], raw[1], raw[2]] : undefined;

/** The checked environment out of what a court's file carries (anything at all), or null when there is nothing in it to use. */
export function readEnvironment(raw: unknown): CourtEnvironment | null {
  if (typeof raw !== 'object' || raw === null) return null;
  const { sky, sun, ambient } = raw as { sky?: { zenith?: unknown, horizon?: unknown } | null, sun?: { direction?: unknown, color?: unknown, intensity?: unknown } | null, ambient?: unknown };
  const environment: CourtEnvironment = {};
  const zenith = triple(sky?.zenith);
  const horizon = triple(sky?.horizon);
  // A sky with only one end known is that color throughout
  if (zenith ?? horizon) {
    environment.zenith = zenith ?? horizon;
    environment.horizon = horizon ?? zenith;
  }
  const probed = triple(sun?.direction);
  const settled = probed ? readGameSky(raw) : null;
  const direction = settled ? inScene(settled.sun) : probed;
  if (direction && Math.hypot(...direction) > 1e-6) {
    const color = triple(sun?.color);
    const intensity = sun?.intensity;
    environment.sun = {
      direction,
      ...(color ? { color } : {}),
      ...(typeof intensity === 'number' && Number.isFinite(intensity) ? { intensity } : {}),
    };
  }
  const light = triple(ambient);
  if (light) environment.ambient = light;
  return Object.keys(environment).length > 0 ? environment : null;
}

/** The sun's strength to use for what the file says: kept within the bounds, or the default when it says none. */
export const sunIntensity = (given: number | undefined): number =>
  given === undefined ? SUN_INTENSITY_DEFAULT : Math.min(SUN_INTENSITY_MAX, Math.max(SUN_INTENSITY_MIN, given));

/** A linear color of the file, as a three.js color (a value above 1 stays: it is light). */
export const linear = (THREE: Three, rgb: Triple3): Color => new THREE.Color().setRGB(rgb[0], rgb[1], rgb[2], THREE.LinearSRGBColorSpace);

/** The direction toward the sun, made unit length and lifted to SUN_LOWEST above the horizon at least. */
export function sunDirection(THREE: Three, direction: Triple3): InstanceType<Three['Vector3']> {
  const toward = new THREE.Vector3(...direction).normalize();
  if (toward.y >= SUN_LOWEST) return toward;
  // Raised along its vertical plane: the same bearing, a higher sun
  const along = Math.hypot(toward.x, toward.z);
  // (straight below has no bearing: it goes straight up)
  if (along < 1e-6) return new THREE.Vector3(0, 1, 0);
  const scale = Math.sqrt(1 - SUN_LOWEST * SUN_LOWEST) / along;
  return new THREE.Vector3(toward.x * scale, SUN_LOWEST, toward.z * scale);
}

/**
 * The sky as a background that follows the camera: one vertical gradient (zenith at the top, the horizon's color from the
 * horizon down) mapped as an equirectangular picture, so it turns with the view and is never clipped by the far plane.
 * Needs a missing end to be given by the other.
 */
export function skyBackground(THREE: Three, zenith: Triple3, horizon: Triple3): Texture {
  const canvas = document.createElement('canvas');
  canvas.width = 1;
  canvas.height = SKY_HEIGHT;
  const context = canvas.getContext('2d')!;
  const gradient = context.createLinearGradient(0, 0, 0, SKY_HEIGHT);
  gradient.addColorStop(0, linear(THREE, zenith).getStyle());
  gradient.addColorStop(SKY_HORIZON_AT, linear(THREE, horizon).getStyle());
  gradient.addColorStop(1, linear(THREE, horizon).getStyle());
  context.fillStyle = gradient;
  context.fillRect(0, 0, 1, SKY_HEIGHT);
  const texture = new THREE.CanvasTexture(canvas);
  texture.colorSpace = THREE.SRGBColorSpace;
  texture.mapping = THREE.EquirectangularReflectionMapping;
  return texture;
}
