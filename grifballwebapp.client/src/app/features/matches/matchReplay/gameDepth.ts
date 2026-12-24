/**
 * How the shaders read a depth picture, whichever way the depth runs: far is 1 (three.js's own), or far is 0 where the
 * renderer has a reversed depth buffer (`reversedDepthBuffer`, WebGL's EXT_clip_control), as the game's has. Reversed
 * and in floats, far things keep their depth apart: with 24 bits and a near plane of 0.2 m, one step is 1 cm at 180 m.
 */
export const DEPTH_GLSL = /* glsl */ `
#ifdef USE_REVERSED_DEPTH_BUFFER
#define DEPTH_IN_CLIP(d) (d)
#define DEPTH_EMPTY(d) ((d) <= 0.0)
#define DEPTH_NEARER(a, b) ((a) > (b))
#define DEPTH_FAR 0.0
#else
#define DEPTH_IN_CLIP(d) ((d) * 2.0 - 1.0)
#define DEPTH_EMPTY(d) ((d) >= 1.0)
#define DEPTH_NEARER(a, b) ((a) < (b))
#define DEPTH_FAR 1.0
#endif
`;

/** A camera drawn with a reversed depth from its first frame (three.js turns one round only once it is drawn with, undoing what was put on its matrix). */
export function reverseDepth(camera: { updateProjectionMatrix(): void }, reversed: boolean): void {
  if (!reversed) return;
  (camera as unknown as { _reversedDepth: boolean })._reversedDepth = true;
  camera.updateProjectionMatrix();
}

/** A camera for a pass over the whole picture, whose shader places its corners itself. three.js asks every camera it draws with to turn its depth round, which a plain one cannot. */
export function flatCamera(THREE: Pick<typeof import('three'), 'Camera'>): InstanceType<(typeof import('three'))['Camera']> {
  return Object.assign(new THREE.Camera(), { updateProjectionMatrix: () => undefined });
}
