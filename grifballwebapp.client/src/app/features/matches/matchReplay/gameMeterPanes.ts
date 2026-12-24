/**
 * What a pane adds to the light the game's exposure is measured of (gameMeter.ts).
 *
 * EXACT (the pixel shaders of the glass, shbc -649484985, the light bridge's hard light, -976954403, and the particles,
 * forward passes whose second picture is the measured light): each lays its own light over what is behind it by its
 * opacity, as its color. The glass's is the sun's and the lamps', as if it were white: what it takes from all round is one
 * cubemap of its own material, a single black texel (bitmap -1148422233), so it has none of that and mirrors nothing. A
 * hard light's is its glow's brightness, a particle's is none.
 *
 * OURS: the panes cover the light behind them as they are drawn (gameMeter.ts). Their own is drawn apart, into a picture
 * as small as what the meter reads, and only when it reads: over the whole frame it cost a millisecond of each.
 */
import { DEPTH_GLSL } from './gameDepth';
import { DRAWN_AS } from './shaderPatch';

type Three = typeof import('three');
type Material = InstanceType<Three['Material']>;
type Mesh = InstanceType<Three['Mesh']>;
type Object3D = InstanceType<Three['Object3D']>;
type Texture = InstanceType<Three['Texture']>;
type Camera = InstanceType<Three['Camera']>;
type Pane = InstanceType<Three['ShaderMaterial']> & { isMeshStandardMaterial?: boolean, isShaderMaterial?: boolean };

/** Whether a material lies over what is behind it by its opacity. */
export const covers = (THREE: Three, { transparent, blending, blendDst }: Material): boolean =>
  transparent && (blending === THREE.NormalBlending || (blending === THREE.CustomBlending && blendDst === THREE.OneMinusSrcAlphaFactor));

/** The layer the panes' own light is drawn on: no camera but the meter's sees it. */
export const PANE_LAYER = 26;

/** Ours: a lit pane that is more clear than this (the floor's plates, the banners' film) covers, but needs no shader for its own light. */
const LEAST_OPACITY = 0.5;

/** What draws it asks of the renderer: WebGL's own. */
export interface PaneRenderer {
  autoClear?: boolean;
  shadowMap?: { autoUpdate: boolean };
  setRenderTarget(target: unknown): void;
  render(scene: Object3D, camera: Camera): void;
}

/** GLSL: a pane behind a solid piece of the frame has no light: the frame's depth, at this pixel of the small picture. */
const HIDDEN = /* glsl */ `${DEPTH_GLSL}
uniform highp sampler2D gameMeterDepth;
uniform vec2 gameMeterTexel;
void meterHidden() { if ( DEPTH_NEARER( texture2D( gameMeterDepth, gl_FragCoord.xy * gameMeterTexel ).r, gl_FragCoord.z ) ) discard; }
`;
const MAIN = 'void main() {';
const behind = (fragment: string, hidden: boolean): string => (hidden ? HIDDEN + fragment.replace(MAIN, `${MAIN}\n\tmeterHidden();`) : fragment);

/** A lit pane's shader with its own measured light and its opacity; `metered` is the shader a solid piece would have. */
export const litPane = (metered: string, hidden = false): string => behind(metered
  .replace(/gl_FragColor\.a = meterLight[^;]*reflectedLight\.directSpecular, (vec3\([^)]*\)) \);/,
    'gl_FragColor = vec4( vec3( gameMeterDirect * RECIPROCAL_PI + dot( reflectedLight.directSpecular, $1 ) ) * diffuseColor.a, diffuseColor.a );\n\treturn;'), hidden);

/** A hard light's shader with its glow's brightness and its opacity. */
export const glowingPane = (fragment: string, luminance: string, hidden = false): string => behind(
  fragment.replace(/\}\s*$/, `  gl_FragColor = vec4( vec3( gl_FragColor.a * dot( gl_FragColor.rgb, ${luminance} ) ), gl_FragColor.a );\n}`), hidden);

/**
 * The panes' own light in a picture of `size` pixels: `metered` gives a lit solid piece's shader the measured light (null:
 * it cannot), `uniforms` what that reads, `depth` the frame's (without one a pane behind a rock counts too).
 */
export function meterPanes(THREE: Three, renderer: PaneRenderer, size: readonly [number, number], { luminance, metered, uniforms, depth }: {
  luminance: string, metered: (fragment: string) => string | null, uniforms: Record<string, { value: unknown }>, depth: Texture | null,
}) {
  const picture = new THREE.WebGLRenderTarget(...size, { type: THREE.HalfFloatType, minFilter: THREE.NearestFilter, magFilter: THREE.NearestFilter, depthBuffer: false });
  const given = depth ? { ...uniforms, gameMeterDepth: { value: depth }, gameMeterTexel: { value: new THREE.Vector2(1 / size[0], 1 / size[1]) } } : uniforms;
  const black = new THREE.Color(0);
  const twins = new Map<Material, { twin: Material, version: number } | null>(), drawn: { mesh: Mesh, twin: Mesh }[] = [], done = new WeakSet<Object3D>();

  const twinOf = (pane: Pane): Material | null => {
    const known = twins.get(pane);
    if (known !== undefined) return known?.twin ?? null;
    const glows = !!pane.isShaderMaterial && 'hlExposure' in pane.uniforms;
    if (!covers(THREE, pane) || !(glows || (pane.isMeshStandardMaterial && pane.opacity >= LEAST_OPACITY))) {
      twins.set(pane, null);
      return null;
    }
    const kept = pane.uniforms;
    // Shared, not copied: they change as it is drawn
    if (glows) pane.uniforms = {};
    const twin = pane.clone() as Pane;
    // clone() starts from the material type's own defines: what was put on this one since (USE_CSM) would be lost: every
    // cascade's light would shine on it at once, and its shaders would be made again once it has it
    if (pane.defines) twin.defines = { ...pane.defines };
    if (glows) {
      pane.uniforms = kept;
      twin.uniforms = { ...kept, ...given };
      twin.fragmentShader = glowingPane(pane.fragmentShader, luminance, !!depth);
    } else {
      twin.onBeforeCompile = (shader, renderer) => {
        pane.onBeforeCompile.call(twin, shader, renderer);
        const lit = metered(shader.fragmentShader);
        if (!lit) return;
        Object.assign(shader.uniforms, given);
        shader.fragmentShader = litPane(lit, !!depth);
      };
    }
    twin.customProgramCacheKey = () => `${pane.customProgramCacheKey()}|meter-pane`;
    twin.userData = { [DRAWN_AS]: true };
    Object.assign(twin, {
      depthTest: false, depthWrite: false, blending: THREE.CustomBlending, blendEquation: THREE.AddEquation, blendSrc: THREE.OneFactor, blendDst: THREE.OneMinusSrcAlphaFactor,
      blendEquationAlpha: null, blendSrcAlpha: null, blendDstAlpha: null,
    });
    twins.set(pane, { twin, version: pane.version });
    return twin;
  };

  return {
    /** The panes' own light, each one's under those before it (red). */
    texture: picture.texture,
    /** Every pane under `shown` has a second mesh that draws its light, and the lights there shine on those. */
    join(shown: Object3D) {
      // What has joined a pane's shader since is in its twin's too
      for (const [pane, found] of twins) {
        if (!found || found.version === pane.version) continue;
        found.version = pane.version;
        // Its opacity's picture comes later (gamePanes.ts)
        const { opacity, alphaMap } = pane as InstanceType<Three['MeshStandardMaterial']>;
        if (alphaMap) Object.assign(found.twin, { opacity, alphaMap });
        if ((pane as Pane).defines && !(pane as Pane).isShaderMaterial) (found.twin as Pane).defines = { ...(pane as Pane).defines };
        found.twin.needsUpdate = true;
      }
      const panes: [Mesh, Material][] = [];
      shown.traverse(part => {
        const mesh = part as Mesh;
        if ((part as { isLight?: boolean }).isLight) part.layers.enable(PANE_LAYER);
        if (!mesh.isMesh || Array.isArray(mesh.material) || done.has(mesh)) return;
        const twin = twinOf(mesh.material as Pane);
        if (twin) panes.push([mesh, twin]);
      });
      for (const [mesh, material] of panes) {
        const twin = new THREE.Mesh(mesh.geometry, material);
        twin.name = 'meter-pane';
        twin.renderOrder = mesh.renderOrder;
        twin.frustumCulled = mesh.frustumCulled;
        twin.layers.set(PANE_LAYER);
        // Nothing to point at, nor to hide
        twin.raycast = () => undefined;
        done.add(mesh).add(twin);
        mesh.add(twin);
        twin.updateMatrixWorld(true);
        drawn.push({ mesh, twin });
      }
    },
    /** Draws their light as `camera` sees them, the scene's shadows as they are. */
    draw(shown: Object3D, camera: Camera) {
      if (!drawn.length) return;
      const scene = shown as Object3D & { background?: unknown };
      const { autoClear, shadowMap } = renderer, shadows = shadowMap?.autoUpdate, { background } = scene, { mask } = camera.layers;
      // One hidden from the camera has no light either
      for (const { mesh, twin } of drawn) twin.visible = mesh.layers.test(camera.layers);
      renderer.setRenderTarget(picture);
      try {
        renderer.autoClear = true;
        if (shadowMap) shadowMap.autoUpdate = false;
        scene.background = black;
        camera.layers.set(PANE_LAYER);
        renderer.render(shown, camera);
      } finally {
        camera.layers.mask = mask;
        scene.background = background;
        renderer.autoClear = autoClear;
        if (shadowMap) shadowMap.autoUpdate = shadows!;
      }
    },
    dispose() {
      picture.dispose();
      for (const { twin } of drawn) twin.removeFromParent();
      for (const found of twins.values()) found?.twin.dispose();
    },
  };
}
