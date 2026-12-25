/**
 * The scene as it was before a court with the game's look came into it, for as long as that one is made: the plain court
 * with its light and its players plays on, and nothing of the new one is seen until all of it is there.
 *
 * It is one scene, nothing is in it twice. What the new court changes is of three kinds: the scene's own settings (its
 * background, what it mirrors, its white light, whether shadows are drawn), the children it adds, and what is joined to
 * the shaders of the materials that stay (a Spartan's take its fog and its shadows). For one drawing all of it is put
 * back, and then the new again. three.js keeps a material's shaders by what they are made of, so both stay made.
 */
type Three = typeof import('three');
type Object3D = InstanceType<Three['Object3D']>;
type Mesh = InstanceType<Three['Mesh']>;
type Material = InstanceType<Three['Material']>;
type Scene = InstanceType<Three['Scene']>;
type Hemisphere = InstanceType<Three['HemisphereLight']>;
interface ShadowMap { enabled: boolean, type: number }

/** What joins a material's shader stands in these of its own, if it has any (three.js's are its class's). */
const JOINED = ['onBeforeCompile', 'customProgramCacheKey'] as const;
type Joined = Partial<Record<(typeof JOINED)[number], unknown>> & { defines: Material['defines'] };

const joinedOf = (material: Material): Joined => ({
  ...Object.fromEntries(JOINED.filter(name => Object.hasOwn(material, name)).map(name => [name, material[name]])),
  defines: material.defines && { ...material.defines },
});
const join = (material: Material, joined: Joined): void => {
  for (const name of JOINED) {
    if (name in joined) Object.assign(material, { [name]: joined[name] });
    else delete (material as Partial<Material>)[name];
  }
  material.defines = joined.defines;
};

const settingsOf = (scene: Scene, white: Hemisphere, shadows: ShadowMap | undefined) => ({
  background: scene.background, environment: scene.environment, environmentIntensity: scene.environmentIntensity,
  color: white.color.clone(), groundColor: white.groundColor.clone(), intensity: white.intensity, enabled: shadows?.enabled ?? false, type: shadows?.type ?? 0,
});
const set = (scene: Scene, white: Hemisphere, shadows: ShadowMap | undefined, to: ReturnType<typeof settingsOf>): void => {
  Object.assign(scene, { background: to.background, environment: to.environment, environmentIntensity: to.environmentIntensity });
  white.color.copy(to.color);
  white.groundColor.copy(to.groundColor);
  white.intensity = to.intensity;
  if (shadows) Object.assign(shadows, { enabled: to.enabled, type: to.type });
};

/** A scene as it was: `once` does one thing with it so, and `forGood` gives what stays in it its own shaders back, for a new court that goes again. */
export interface AsItWas { once(work: () => void): void, forGood(): void }

/** Remembers `scene` as it is. `plain` is the court that shows then, `others` are scenes beside it whose materials the new court joins too. */
export function asItWas(scene: Scene, white: Hemisphere, plain: Object3D, shadows?: ShadowMap, others: readonly Object3D[] = []): AsItWas {
  const there = new Set(scene.children), settings = settingsOf(scene, white, shadows), materials = new Map<Material, Joined>();
  for (const root of [scene, ...others]) root.traverse(part => { for (const material of [(part as Mesh).material ?? []].flat()) if (!materials.has(material)) materials.set(material, joinedOf(material)); });
  const once = (work: () => void) => {
    const now = settingsOf(scene, white, shadows), joined = [...materials.keys()].map(material => [material, joinedOf(material)] as const);
    const come = scene.children.filter(child => !there.has(child) && child.visible), { visible } = plain;
    set(scene, white, shadows, settings);
    for (const [material, was] of materials) join(material, was);
    for (const child of come) child.visible = false;
    plain.visible = true;
    try {
      work();
    } finally {
      plain.visible = visible;
      for (const child of come) child.visible = true;
      for (const [material, is] of joined) join(material, is);
      set(scene, white, shadows, now);
    }
  };
  const forGood = () => {
    for (const [material, was] of materials) {
      join(material, was);
      material.needsUpdate = true;
    }
  };
  return { once, forGood };
}
