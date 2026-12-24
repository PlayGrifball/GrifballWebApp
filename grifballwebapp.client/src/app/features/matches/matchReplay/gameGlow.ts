import type { Material, Mesh, Object3D } from 'three';
import { INFINITE_COATING_EXTENSION } from '../../players';

/**
 * A court's glowing layers: its floor's lines and circles, the trim lines of its Forerunner pieces, its lamps.
 *
 * Exact (the game's tags): a Forge swatch's layer has an emissive amount far above 1 ("Forerunner Emissive" 13,
 * "Emissive" 51), and a map's own material names the swatch of each layer. The render service carries the amount in
 * the court's file: a coating zone's `emissive`, and a baked material's KHR_materials_emissive_strength (three.js's
 * loader reads that as the material's emissiveIntensity), whose picture holds the glow over it.
 *
 * INFERRED (Ekur's graph of the layered shader; the pixel shader was not read): the game adds the layer's color times
 * that amount to the light the surface gives off, in the units of its lights. The game's lights have no 1 / pi
 * (replayScene.ts's GAME_LIGHT_SCALE), so a surface of albedo a under a light of value S shows a x S and a glowing
 * layer of color c shows c x amount beside it: three.js's emissive radiance is that sum's second term as it is, with
 * no scale of its own. The frame's one exposure (gameDisplay.ts's GAME_EXPOSURE_EV) then takes both alike.
 *
 * So through the game's display the amounts are drawn as the file has them. Without it (a phone that cannot, a court file with no
 * grade table) the court is lit by this viewer's own lights, about one in value, where a glow of 13 or 51 times its
 * color would be a white blot: there the glow is held to its color, as courts were drawn before the file had the
 * amounts.
 */
export const OWN_GLOW = 1;

interface GlowZone { emissive?: number }
interface Glowing extends Material { emissiveIntensity?: number }

const materialsOf = (mesh: Mesh): Material[] => (Array.isArray(mesh.material) ? mesh.material : [mesh.material]);
const zonesOf = (material: Material): (GlowZone | null)[] => {
  const coating = (material.userData?.['gltfExtensions'] as Record<string, { zones?: (GlowZone | null)[] }> | undefined)?.[INFINITE_COATING_EXTENSION];
  return Array.isArray(coating?.zones) ? coating.zones : [];
};

/**
 * Holds a court's glow to its own colors (OWN_GLOW), for a frame that is not drawn through the game's display: every
 * material's emissive strength and every coating zone's emissive amount above it. Before the coatings are applied
 * (they read the zones once). How many materials were held.
 */
export function holdCourtGlow(root: Object3D): number {
  const seen = new Set<Material>();
  let held = 0;
  root.traverse(part => {
    const mesh = part as Mesh;
    if (!mesh.isMesh) return;
    for (const material of materialsOf(mesh)) {
      if (!material || seen.has(material)) continue;
      seen.add(material);
      let changed = false;
      const lit = material as Glowing;
      if (typeof lit.emissiveIntensity === 'number' && lit.emissiveIntensity > OWN_GLOW) {
        lit.emissiveIntensity = OWN_GLOW;
        changed = true;
      }
      for (const zone of zonesOf(material)) {
        if (zone && typeof zone.emissive === 'number' && zone.emissive > OWN_GLOW) {
          zone.emissive = OWN_GLOW;
          changed = true;
        }
      }
      if (changed) held++;
    }
  });
  return held;
}
