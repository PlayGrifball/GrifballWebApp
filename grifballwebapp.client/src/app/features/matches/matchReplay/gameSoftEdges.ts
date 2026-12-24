/**
 * Soft edges for what is drawn over the court through its own shader (steam, spray, streaks, birds): it fades out where
 * something solid stands close behind it, instead of ending in a hard line there.
 *
 * EXACT (the particles' pixel shaders, shbc -664500537 and 1529962723): alpha x saturate((the depth behind the pixel - the
 * pixel's own) / (the material's DepthFadeRange x the effect's size scale))^DepthFadeExponent, both depths along the view.
 */
import { DEPTH_GLSL } from './gameDepth';

type Three = typeof import('three');
type Camera = InstanceType<Three['PerspectiveCamera']>;

/** The solid pieces' depth as the soft edges read it: shared by every effect of a court. */
export function behindUniforms(THREE: Three) {
  return {
    gameBehind: { value: null as unknown }, gameBehindTexel: { value: new THREE.Vector2(1, 1) },
    gameBehindInverse: { value: new THREE.Matrix4() }, gameBehindSeen: { value: 0 },
  };
}
export type BehindUniforms = ReturnType<typeof behindUniforms>;

/** Before a frame is drawn: `depth` is the solid pieces' depth in this view (null without one: hard edges), as large as the frame. */
export function lookBehind(uniforms: BehindUniforms, depth: unknown, width: number, height: number, camera: Camera): void {
  uniforms.gameBehind.value = depth;
  uniforms.gameBehindSeen.value = depth ? 1 : 0;
  uniforms.gameBehindTexel.value.set(1 / Math.max(1, width), 1 / Math.max(1, height));
  uniforms.gameBehindInverse.value.copy(camera.projectionMatrixInverse);
}

/** A fragment shader's soft edge: `viewZ` is the pixel's place along the view (negative in front), the range in meters. */
export const SOFT_EDGE_GLSL = /* glsl */ `${DEPTH_GLSL}
uniform sampler2D gameBehind;
uniform vec2 gameBehindTexel;
uniform mat4 gameBehindInverse;
uniform float gameBehindSeen, softRange;
float softEdge(float viewZ) {
  if (gameBehindSeen < 0.5 || softRange <= 0.0) return 1.0;
  vec2 uv = gl_FragCoord.xy * gameBehindTexel;
  float depth = texture2D(gameBehind, uv).r;
  if (DEPTH_EMPTY(depth)) return 1.0;
  vec4 behind = gameBehindInverse * vec4(uv * 2.0 - 1.0, DEPTH_IN_CLIP(depth), 1.0);
  return clamp((viewZ - behind.z / behind.w) / softRange, 0.0, 1.0);
}
`;
