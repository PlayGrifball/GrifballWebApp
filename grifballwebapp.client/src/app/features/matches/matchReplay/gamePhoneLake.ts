import { joinShader } from './shaderPatch';

type Three = typeof import('three');
type Object3D = InstanceType<Three['Object3D']>;
type Mesh = InstanceType<Three['Mesh']>;
type Water = InstanceType<Three['MeshStandardMaterial']>;

/**
 * A lake on a phone, which draws no water (gameWater.ts's shader reads what lies under it, a second pass over the
 * court): its sheet as the court's file has it, a dark smooth surface that mirrors the sky, told to look as the game's
 * lake does from afar. Its bed is seen through it, blended in the frame's one pass: as much of it wherever it lies, where
 * the game's fades with the water's depth.
 * FITTED to the game's own pictures of Sigma Stadium's lake (shots 5 and 20): its green, and the one glint of the sun
 * where the sheet's own waves, too fine for a pixel, scattered white dots over a third of it.
 */
export const LAKE_LOOK = {
  /** How much of it hides its bed: from 0.4 to 1 the nearest to the game's in shots 3, 5, 20 and 22, with the colors below. */
  opacity: 0.65,
  roughness: 0.07,
  waves: 0.22,
  mirrored: 0.25,
  color: [0.03, 0.045, 0.01],
} as const;

/** No wider than this it is a pane or a floor's plate, in meters. */
const LAKE_METERS = 200;

/** Whether a mesh is a map's lake: one opaque, smooth sheet of a few corners, hundreds of meters wide, with waves (a normal picture). */
export function isLake(THREE: Three, part: Object3D): part is Mesh {
  const mesh = part as Mesh;
  if (!mesh.isMesh || Array.isArray(mesh.material)) return false;
  const material = mesh.material as Water;
  if (!material.isMeshStandardMaterial || material.transparent || !material.normalMap || material.map || material.roughness > 0.1 || material.metalness > 0) return false;
  const size = new THREE.Box3().setFromObject(mesh).getSize(new THREE.Vector3());
  return size.y < 1 && Math.min(size.x, size.z) > LAKE_METERS;
}

/** The lakes under `root` drawn so. How many there were. */
export function phoneLakes(THREE: Three, root: Object3D): number {
  let lakes = 0;
  root.traverse(part => {
    if (!isLake(THREE, part)) return;
    const material = part.material as Water;
    material.roughness = LAKE_LOOK.roughness;
    material.normalScale.multiplyScalar(LAKE_LOOK.waves);
    material.color.setRGB(...LAKE_LOOK.color, THREE.LinearSRGBColorSpace);
    joinShader(material, 'phone-lake', shader => {
      shader.fragmentShader = shader.fragmentShader.replace('#include <lights_fragment_end>', `#include <lights_fragment_end>\n\treflectedLight.indirectSpecular *= ${LAKE_LOOK.mirrored.toFixed(2)};`);
    });
    material.transparent = true;
    material.opacity = LAKE_LOOK.opacity;
    // Before the court's panes: its middle may be nearer than theirs, and it would cover them
    part.renderOrder = -1;
    lakes++;
  });
  return lakes;
}
