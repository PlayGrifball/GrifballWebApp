/**
 * Fewer different shaders for a court. The browser makes a lit shader of the replay in about a second, a few at a time,
 * and three.js asks for another one for every way two materials differ: whether each has a picture of a kind, whether a
 * piece is drawn alone or as one of a set. A whole map had some thirty, most of the wait until it showed.
 *
 * The picture is the same: a picture that a material has not is white here, which its color, its glow, its roughness,
 * its metal and its occlusion are multiplied by.
 */
type Three = typeof import('three');
type Object3D = InstanceType<Three['Object3D']>;
type Mesh = InstanceType<Three['Mesh']>;
type Material = InstanceType<Three['Material']>;
type Lit = InstanceType<Three['MeshStandardMaterial']>;
type Texture = InstanceType<Three['Texture']>;

/** The pictures of a baked piece whose white leaves it as it is. A normal picture is not among them: those with one keep their own shader. */
export const WHITE_FOR = ['map', 'emissiveMap', 'roughnessMap', 'metalnessMap', 'aoMap'] as const;

/** Whether a material is a plain lit one, solid or see-through, whose shader is made of its pictures alone: no coating's, rock's or water's. */
export function plainLook(material: Material): material is Lit {
  const lit = material as Lit;
  return !!lit.isMeshStandardMaterial && lit.alphaTest === 0 && !lit.normalMap && !lit.userData['coated'] && !Object.keys(lit.defines ?? {}).some(name => /^(ROCK|GRIME)/.test(name));
}

/**
 * Has every plain look under `root` (plainLook) but those `left` out read all of WHITE_FOR, a white picture for what it has not: one
 * shader for them all. Gives the white picture, to be let go of with the court; null when none was needed.
 */
export function sameLooks(THREE: Three, root: Object3D, left: (material: Material) => boolean = () => false): Texture | null {
  const looks = new Set<Lit>();
  root.traverse(part => {
    const { material } = part as Mesh;
    for (const one of material ? [material].flat() : []) if (plainLook(one) && !left(one)) looks.add(one);
  });
  const lacking = [...looks].filter(look => WHITE_FOR.some(name => !look[name]));
  if (lacking.length === 0) return null;
  const white = new THREE.DataTexture(new Uint8Array([255, 255, 255, 255]), 1, 1);
  white.name = 'white';
  white.needsUpdate = true;
  for (const look of lacking) {
    for (const name of WHITE_FOR) look[name] ??= white;
    look.needsUpdate = true;
  }
  return white;
}
