/**
 * The mottles of the court's glass panes, seen near by on their pale rims. Exact: the glass shader (1266253794) takes a
 * pane's opacity from the red of its alpha picture, through the picture's sRGB curve. That red has five bits and is
 * mostly two values (0.67 and 0.62 for "Glass Transparent 80%"), in the blocks the picture is compressed in, stretched
 * over a wall 23 or 30 units long. The render service carries it as gray in the PLAYGRIFBALL_glass material extension
 * ({ texCoord, textures: { opacity } }). A court's file without it, an older one or a phone's copy, keeps the pane's
 * one opacity, the picture's mean. Not carried: the glass's color and roughness by its control picture. MEASURED with
 * all of them laid on in Sigma Stadium's shot 7: the rim's patches are 3.7% of its light by the opacity, 0.8% by the
 * color, 0.6% with neither (the light's own), and 4.9% in the game.
 */
import type { AppLog } from '@core/telemetry/appLog';
import { joinShader } from './shaderPatch';

type Three = typeof import('three');
type Object3D = InstanceType<Three['Object3D']>;
type Mesh = InstanceType<Three['Mesh']>;
type Texture = InstanceType<Three['Texture']>;
type Glass = InstanceType<Three['MeshStandardMaterial']>;

export const GLASS_EXTENSION = 'PLAYGRIFBALL_glass';

interface GlassPicture { texCoord?: number, textures?: { opacity?: number } }

const pictureOf = (material: Glass) => (material.userData['gltfExtensions'] as Record<string, GlassPicture> | undefined)?.[GLASS_EXTENSION];
/** A UV set's attribute, as three.js names them. */
const ATTRIBUTE = ['uv', 'uv1', 'uv2', 'uv3'];

/**
 * A pane mirrors nothing and has no light from all round: the sun and the lamps are its only light. Exact: the glass
 * shader reads one cubemap for that, its material's own (bitmap -1148422233), which is one black texel. With the
 * court's mirrors in them the panes' lower edges stood pale where the game's are a dark teal.
 */
const mirrorsNothing = (material: Glass): void => joinShader(material, 'pane-without-mirrors', shader => {
  shader.fragmentShader = shader.fragmentShader.replace('vec3 totalDiffuse =', 'reflectedLight.indirectDiffuse = reflectedLight.indirectSpecular = vec3( 0.0 );\n\tvec3 totalDiffuse =');
});

/**
 * Gives every pane under `root` whose material carries its opacity picture that picture, in place of its one opacity.
 * A material worn by a mesh without the coordinates the picture is read through, or whose picture does not load, stays
 * as it is. Returns how many materials took theirs.
 */
export async function applyGamePanes(THREE: Three, root: Object3D, loadTexture: (index: number) => Promise<Texture>, log: Pick<AppLog, 'warn'>, anisotropy = 1): Promise<number> {
  const panes = new Map<Glass, Mesh[]>();
  root.traverse(part => {
    const mesh = part as Mesh;
    if (!mesh.isMesh) return;
    for (const material of [mesh.material].flat() as Glass[]) if (pictureOf(material)?.textures?.opacity !== undefined) panes.set(material, [...(panes.get(material) ?? []), mesh]);
  });
  for (const material of panes.keys()) mirrorsNothing(material);
  let taken = 0;
  for (const [material, meshes] of panes) {
    const { texCoord = 0, textures } = pictureOf(material)!;
    if (!meshes.every(mesh => mesh.geometry.getAttribute(ATTRIBUTE[texCoord]))) continue;
    try {
      const picture = await loadTexture(textures!.opacity!);
      picture.anisotropy = anisotropy;
      picture.channel = texCoord;
      picture.colorSpace = THREE.SRGBColorSpace;
      picture.wrapS = picture.wrapT = THREE.RepeatWrapping;
      picture.needsUpdate = true;
      material.alphaMap = picture;
      material.opacity = 1;
      material.needsUpdate = true;
      taken++;
    } catch (error) {
      log.warn('A glass pane\'s opacity picture did not load: it keeps its one opacity', error);
    }
  }
  return taken;
}
