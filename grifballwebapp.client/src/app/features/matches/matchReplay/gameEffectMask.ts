/**
 * Where a map's effects lie on the picture, for the temporal antialiasing (gameTemporal.ts): what glows or drifts there
 * is not what stood there a frame ago, so the frames before count for less. Without it a waterfall is worn smooth.
 *
 * EXACT, exe 6.10026.19225.0 (`taa_transparents_masking`, on by default; the effects' own shaders, their variant with a
 * third target: shbc 1036376850 for the energy stream): the mask is saturate((L + (L a - L) byAlpha) strength), L the
 * brightness of the effect's color at the camera's exposure, a its alpha; `taaMaskConstants` as each effect's tag has
 * them (EFFECT_MASKS). Hidden effects are left out by the court's depth.
 * INFERRED: where two lie over each other the greater counts.
 */
type Three = typeof import('three');
type Object3D = InstanceType<Three['Object3D']>;
type Camera = InstanceType<Three['Camera']>;
type Texture = InstanceType<Three['Texture']>;
type ShaderMaterial = InstanceType<Three['ShaderMaterial']>;
type Mesh = InstanceType<Three['Mesh']>;

export interface MaskRenderer {
  autoClear: boolean;
  setRenderTarget(target: unknown): void;
  getRenderTarget(): unknown;
  clear(color?: boolean, depth?: boolean, stencil?: boolean): void;
  render(scene: Object3D, camera: Camera): void;
}

/** Exact: each effect's mask numbers, by the start of its mesh's name (the first that fits). */
const EFFECT_MASKS: readonly { name: string, strength: number, byAlpha: number }[] = [
  { name: 'game-stream-', strength: 5, byAlpha: 1 },
  // The splashes at the waterfall's foot
  { name: 'game-effect-splashes-', strength: 2, byAlpha: 1 },
  { name: 'game-effect-birds-', strength: 2, byAlpha: 1 },
  { name: 'game-effect-', strength: 2, byAlpha: 0.25 },
  { name: 'game-beam-ballLayer', strength: 2, byAlpha: 0.25 },
  { name: 'game-beam-ball', strength: 2, byAlpha: 1 },
  { name: 'game-beam-', strength: 2, byAlpha: 0.25 },
];
export const effectMaskOf = (name: string) => EFFECT_MASKS.find(mask => name.startsWith(mask.name)) ?? null;

/** An effect's fragment shader, ending in its mask instead of its color. */
export function maskedFragment(fragmentShader: string): string {
  const end = fragmentShader.lastIndexOf('}');
  return `uniform float maskExposure;\nuniform vec2 maskNumbers;\n${fragmentShader.slice(0, end)}
  float maskLight = dot(gl_FragColor.rgb, vec3(0.3086, 0.6094, 0.082)) * maskExposure;
  gl_FragColor = vec4(clamp((maskLight + (maskLight * gl_FragColor.a - maskLight) * maskNumbers.y) * maskNumbers.x, 0.0, 1.0));
${fragmentShader.slice(end)}`;
}

/**
 * The mask of the effects under `court`, or null when it has none. `depth` is the frame's own depth texture, `exposure`
 * the uniform its light is multiplied by. `resize` goes before the frame is drawn, `draw` after its effects.
 */
export function gameEffectMask(THREE: Three, renderer: MaskRenderer, court: Object3D, depth: NonNullable<InstanceType<Three['WebGLRenderTarget']>['depthTexture']>, exposure: { value: number }) {
  const materials = new Map<ShaderMaterial, ShaderMaterial>();
  const scene = new THREE.Scene();
  scene.name = 'game-effect-mask';
  scene.matrixWorldAutoUpdate = false;
  court.traverse(part => {
    const mesh = part as Mesh, numbers = effectMaskOf(mesh.name), own = mesh.material as ShaderMaterial | undefined;
    if (!numbers || !mesh.isMesh || !own?.isShaderMaterial) return;
    // The effect's own uniforms, which move with it
    const material = materials.get(own) ?? new THREE.ShaderMaterial({
      vertexShader: own.vertexShader, fragmentShader: maskedFragment(own.fragmentShader), defines: own.defines, side: own.side, transparent: true, depthWrite: false,
      uniforms: { ...own.uniforms, maskExposure: exposure, maskNumbers: { value: new THREE.Vector2(numbers.strength, numbers.byAlpha) } },
      blending: THREE.CustomBlending, blendEquation: THREE.MaxEquation, blendSrc: THREE.OneFactor, blendDst: THREE.OneFactor,
    });
    materials.set(own, material);
    const stand = new THREE.Mesh(mesh.geometry, material);
    stand.frustumCulled = stand.matrixAutoUpdate = false;
    // One that says by itself whether it is in the view (a beacon's) is masked when it is drawn
    if (Object.hasOwn(mesh, 'intersectsFrustum')) Object.assign(stand, { frustumCulled: mesh.frustumCulled, intersectsFrustum: mesh.intersectsFrustum });
    stand.matrixWorld = mesh.matrixWorld;
    scene.add(stand);
  });
  if (scene.children.length === 0) return null;
  const target = new THREE.WebGLRenderTarget(1, 1, { format: THREE.RedFormat, depthTexture: depth, minFilter: THREE.NearestFilter, magFilter: THREE.NearestFilter });
  return {
    texture: target.texture as Texture,
    scene,
    resize(width: number, height: number) {
      if (target.width !== width || target.height !== height) target.setSize(width, height);
    },
    draw(camera: Camera) {
      const before = renderer.getRenderTarget(), clearing = renderer.autoClear;
      renderer.setRenderTarget(target);
      renderer.autoClear = false;
      renderer.clear(true, false, false);
      renderer.render(scene, camera);
      renderer.autoClear = clearing;
      renderer.setRenderTarget(before);
    },
    dispose() {
      target.depthTexture = null;
      target.dispose();
      for (const material of materials.values()) material.dispose();
    },
  };
}
export type GameEffectMask = NonNullable<ReturnType<typeof gameEffectMask>>;
