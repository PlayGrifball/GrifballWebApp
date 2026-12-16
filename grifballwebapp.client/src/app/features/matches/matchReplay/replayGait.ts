/**
 * How a Spartan's body is held as it moves about the court. The models come with stances and emotes but no running,
 * so the legs are swung here from what the film tells: how far the player has gone this life, how fast, and when
 * they swung. Angles are radians about the Spartan's own side-to-side axis (positive swings a leg forward) unless
 * said otherwise.
 */
export interface Gait {
  leftThigh: number,
  rightThigh: number,
  /** How far each knee is bent back (zero or less). */
  leftKnee: number,
  rightKnee: number,
  /** The body bowed forward from the hips (zero or more). */
  lean: number,
  /** The body turned about its upright, through a swing. */
  twist: number,
}

/** Feet covered by one full stride (a step of each leg). */
export const strideFeet = 9;
/** Feet a second at which the legs swing their widest. */
export const runSpeed = 18;
/** How long a swing of the hammer takes, in seconds. */
export const swingSeconds = 0.45;

const thighSwing = 0.75;
const kneeRest = 0.2;
const kneeSwing = 0.95;
const runLean = 0.16;
const swingLean = 0.7;
const swingTwist = 0.55;

/**
 * The body `walked` feet into a life at `speed` feet a second, `swing` seconds after they last swung (null: not
 * swinging). Standing still and not swinging, it is all zeros: the model's own stance.
 */
export function gaitAt(walked: number, speed: number, swing: number | null): Gait {
  const effort = Math.max(0, Math.min(1, speed / runSpeed));
  const phase = (walked / strideFeet) * 2 * Math.PI;
  // A knee bends while its leg comes forward from behind (the thigh's swing is rising)
  const knee = (at: number) => effort === 0 ? 0 : -effort * (kneeRest + kneeSwing * Math.max(0, Math.cos(at)));
  const through = swing !== null && swing >= 0 && swing < swingSeconds ? Math.sin((swing / swingSeconds) * Math.PI) : 0;
  return {
    leftThigh: effort * thighSwing * Math.sin(phase),
    rightThigh: effort * thighSwing * Math.sin(phase + Math.PI),
    leftKnee: knee(phase),
    rightKnee: knee(phase + Math.PI),
    lean: effort * runLean + through * swingLean,
    twist: through * swingTwist,
  };
}
