/**
 * What a pane adds to the light the game's exposure is measured of (gameMeter.ts).
 *
 * EXACT (the pixel shaders of the glass, shbc -649484985, the light bridge's hard light, -976954403, and the particles,
 * forward passes whose second picture is the measured light): each lays its own light over what is behind it by its
 * opacity, as its color. The glass's is that of a solid piece, as if it were white: the level's cubemap, blurred, its
 * highlights and what it mirrors. A hard light's is its glow's brightness, a particle's is none.
 *
 * OURS: the measured light stands in the picture's alpha, whose blending takes the opacity from there too; so a pane
 * covers the light behind it as it is drawn (gameMeter.ts), and is drawn once more for its own light alone.
 */
import { DRAWN_AS } from './shaderPatch';

type Three = typeof import('three');
type Material = InstanceType<Three['Material']>;
type Mesh = InstanceType<Three['Mesh']>;
type Object3D = InstanceType<Three['Object3D']>;
type Pane = InstanceType<Three['ShaderMaterial']> & { isMeshStandardMaterial?: boolean, isShaderMaterial?: boolean };

/** Whether a material lies over what is behind it by its opacity. */
export const covers = (THREE: Three, { transparent, blending, blendDst }: Material): boolean =>
  transparent && (blending === THREE.NormalBlending || (blending === THREE.CustomBlending && blendDst === THREE.OneMinusSrcAlphaFactor));

/** A lit pane's shader with its own measured light, times its opacity, in its alpha; `metered` is the shader a solid piece would have. */
export const litPane = (metered: string): string => metered
  // A pane takes its light from all round from the level's cubemap, not from the probes, and no share of it is kept back
  .replace('float meterF0 =', 'vec3 meterCube = getIBLIrradiance( geometryNormal );\n\tfloat meterF0 =')
  .replace(/float meterLight = dot\( irradiance, (vec3\([^)]*\)) \)[^*]*/, 'float meterLight = dot( meterCube, $1 ) ')
  .replace(/gl_FragColor\.a = (meterLight[^;]*)reflectedLight\.directSpecular([^;]*);/, 'gl_FragColor = vec4( 0.0, 0.0, 0.0, diffuseColor.a * ( $1reflectedLight.directSpecular + reflectedLight.indirectSpecular$2 ) );');

/** A hard light's shader with its glow's brightness, times its opacity, in its alpha. */
export const glowingPane = (fragment: string, luminance: string): string =>
  fragment.replace(/\}\s*$/, `  gl_FragColor = vec4( 0.0, 0.0, 0.0, gl_FragColor.a * dot( gl_FragColor.rgb, ${luminance} ) );\n}`);

/** The panes' own light: `metered` gives a lit solid piece's shader the measured light (null: it cannot), `uniforms` what that reads. */
export function meterPanes(THREE: Three, luminance: string, metered: (fragment: string) => string | null, uniforms: Record<string, { value: unknown }>) {
  const twins = new Map<Material, { twin: Material, version: number } | null>(), drawn: { mesh: Mesh, twin: Mesh }[] = [], done = new WeakSet<Object3D>();

  const twinOf = (pane: Pane): Material | null => {
    const known = twins.get(pane);
    if (known !== undefined) return known?.twin ?? null;
    const glows = !!pane.isShaderMaterial && 'hlExposure' in pane.uniforms;
    if (!covers(THREE, pane) || !(pane.isMeshStandardMaterial || glows)) {
      twins.set(pane, null);
      return null;
    }
    const kept = pane.uniforms;
    // Shared, not copied: they change as it is drawn
    if (glows) pane.uniforms = {};
    const twin = pane.clone() as Pane;
    // clone() starts from the material type's own defines: what was put on this one since (USE_CSM) would be lost, and its shaders made again once it has it
    if (pane.defines) twin.defines = { ...pane.defines };
    if (glows) {
      pane.uniforms = twin.uniforms = kept;
      twin.fragmentShader = glowingPane(pane.fragmentShader, luminance);
    } else {
      twin.onBeforeCompile = (shader, renderer) => {
        pane.onBeforeCompile.call(twin, shader, renderer);
        const lit = metered(shader.fragmentShader);
        if (!lit) return;
        Object.assign(shader.uniforms, uniforms);
        shader.fragmentShader = litPane(lit);
      };
    }
    twin.customProgramCacheKey = () => `${pane.customProgramCacheKey()}|meter-pane`;
    twin.userData = { [DRAWN_AS]: true };
    Object.assign(twin, {
      depthWrite: false, blending: THREE.CustomBlending, blendEquation: THREE.AddEquation, blendSrc: THREE.ZeroFactor, blendDst: THREE.OneFactor,
      blendEquationAlpha: THREE.AddEquation, blendSrcAlpha: THREE.OneFactor, blendDstAlpha: THREE.OneFactor,
    });
    twins.set(pane, { twin, version: pane.version });
    return twin;
  };

  return {
    /** Every pane under `shown` is drawn once more for its light, right after itself. */
    join(shown: Object3D) {
      // What has joined a pane's shader since is in its twin's too
      for (const [pane, found] of twins) {
        if (!found || found.version === pane.version) continue;
        found.version = pane.version;
        // Its opacity's picture comes later (gamePanes.ts)
        const { opacity, alphaMap } = pane as InstanceType<Three['MeshStandardMaterial']>;
        if (alphaMap) Object.assign(found.twin, { opacity, alphaMap });
        found.twin.needsUpdate = true;
      }
      const panes: [Mesh, Material][] = [];
      shown.traverse(part => {
        const mesh = part as Mesh;
        if (!mesh.isMesh || Array.isArray(mesh.material) || done.has(mesh)) return;
        const twin = twinOf(mesh.material as Pane);
        if (twin) panes.push([mesh, twin]);
      });
      for (const [mesh, material] of panes) {
        const twin = new THREE.Mesh(mesh.geometry, material);
        twin.name = 'meter-pane';
        twin.renderOrder = mesh.renderOrder;
        twin.frustumCulled = mesh.frustumCulled;
        // Nothing to point at, nor to hide
        twin.raycast = () => undefined;
        done.add(mesh).add(twin);
        mesh.add(twin);
        twin.updateMatrixWorld(true);
        drawn.push({ mesh, twin });
      }
    },
    /** Before each frame: a pane hidden from the camera has no light either. */
    follow() {
      for (const { mesh, twin } of drawn) twin.layers.mask = mesh.layers.mask;
    },
    dispose() {
      for (const { twin } of drawn) twin.removeFromParent();
      for (const found of twins.values()) found?.twin.dispose();
    },
  };
}
