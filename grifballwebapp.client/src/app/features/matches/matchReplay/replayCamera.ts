/**
 * Where the camera is when it rides with a player, as the game's theater has it: behind and above them looking the
 * way they aim (third person), or at their eyes (first person). Positions are the scene's: meters, y up, a player's
 * front at angle `yaw` being (cos yaw, 0, -sin yaw).
 */
export type Triple = [number, number, number];

/** A camera's place and what it looks at. */
export interface CameraShot {
  position: Triple,
  target: Triple,
  /** How much it sees from bottom to top, in degrees; without it, as much as it does. */
  view?: number,
}

/** How far behind and above a player's feet the third-person camera rides, and how far ahead of them it looks, in meters. */
export const chaseBack = 4.2;
export const chaseUp = 2.5;
export const chaseAhead = 6;
/** How high a Spartan's eyes are above their feet, in meters. */
export const eyeHeight = 1.9;
/** The widest the view is ever turned up or down, in radians: straight up has no "ahead". */
const steepest = 1.4;

/** The way a player aims, as a unit vector: `pitch` up from level (0 when the film has none). */
export function aimOf(yaw: number, pitch: number | null): Triple {
  const up = Math.max(-steepest, Math.min(steepest, pitch ?? 0));
  return [Math.cos(yaw) * Math.cos(up), Math.sin(up), -Math.sin(yaw) * Math.cos(up)];
}

/** Third person: behind the player along their aim and above them, looking past them at what they look at. */
export function chaseShot(feet: Triple, yaw: number, pitch: number | null): CameraShot {
  const [ax, ay, az] = aimOf(yaw, pitch);
  // The camera swings on the level only: it stays above the floor however far down they look
  const [bx, bz] = [Math.cos(yaw), -Math.sin(yaw)];
  return {
    position: [feet[0] - bx * chaseBack, feet[1] + chaseUp, feet[2] - bz * chaseBack],
    target: [feet[0] + ax * chaseAhead, feet[1] + eyeHeight + ay * chaseAhead, feet[2] + az * chaseAhead],
  };
}

/** First person: at the player's eyes, looking the way they aim. */
export function eyeShot(feet: Triple, yaw: number, pitch: number | null): CameraShot {
  const [ax, ay, az] = aimOf(yaw, pitch);
  const eye: Triple = [feet[0], feet[1] + eyeHeight, feet[2]];
  return { position: eye, target: [eye[0] + ax, eye[1] + ay, eye[2] + az] };
}

/** How wide the game's view is across, in degrees: its default field of view. */
export const eyeAcross = 78;

/** The view's height in degrees (what a three.js camera's `fov` is) for the game's width across, on a view `aspect` wide to its height. */
export function eyeFieldOfView(aspect: number): number {
  const half = (eyeAcross * Math.PI) / 360;
  return (2 * Math.atan(Math.tan(half) / (aspect > 0 ? aspect : 1)) * 180) / Math.PI;
}
