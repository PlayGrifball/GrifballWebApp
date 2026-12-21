import type { AppLog } from '@core/telemetry/appLog';

/** What a rendered Spartan's model needs before it is shown, wherever it is shown (a profile, a team's row). */

type Three = typeof import('three');
type Picture = ImageBitmapSource & { width: number; height: number; close?: () => void };

/** The turn about the vertical that faces a model the camera (+z): a model's front is its +x. */
export const FACING_CAMERA = -Math.PI / 2;

/** A window narrower than this many CSS pixels is a phone's: the place where memory runs out. */
export const PHONE_WIDTH = 700;

/**
 * Whether to keep a phone's pictures: a narrow screen, or one used by touch whatever its width (a phone held sideways is
 * past PHONE_WIDTH, and a tablet has a phone's graphics memory more than a desktop's). Never on the server.
 */
export const onPhone = (): boolean => typeof window !== 'undefined' && (window.innerWidth < PHONE_WIDTH || window.matchMedia('(pointer: coarse)').matches);

/**
 * The address of a model's phone copy (the render service's ?phone=true): the same model, its pictures already as small
 * as a phone keeps them, so a phone never downloads or decodes the large ones only to shrink them.
 */
export const phoneCopy = (url: string): string => url + (url.includes('?') ? '&' : '?') + 'phone=true';

/**
 * The largest side a texture is kept at, for a view of this many Spartans in a window this wide: the Spartan's height on
 * screen in device pixels, as a power of two from 128 to 512 (the renders' own size), since a texture covers one piece
 * of armor, a small part of the Spartan. On a phone, at most 256 for one Spartan and 128 for a row, even with no size
 * to go by: full size, a phone runs out of memory after two Spartans. Elsewhere, null (keep them all as they are) while
 * the canvas has no size. Worked out once, as the Spartan loads: a phone turned or a window made larger afterwards
 * keeps it.
 */
export const textureSize = (windowWidth: number, spartans: number, spartanPixels: number): number | null => {
  const onPhone = spartans > 1 ? 128 : 256;
  // A phone keeps to its cap even with no size to go by: full size is what runs it out of memory
  if (spartanPixels === 0) return windowWidth < PHONE_WIDTH ? onPhone : null;
  const largest = windowWidth >= PHONE_WIDTH ? 512 : onPhone;
  let size = 128;
  while (size < largest && size * 2 <= spartanPixels) size *= 2;
  return size;
};

/**
 * The pictures of every texture the model's materials draw with, each once (textures the loader cloned share one). The
 * energy sword blade's are left out: its palette and gradient are looked up a row at a time, and scaled they blend.
 */
const sourcesOf = (THREE: Three, root: InstanceType<Three['Object3D']>): Set<InstanceType<Three['Texture']>['source']> => {
  const found = new Set<InstanceType<Three['Texture']>['source']>();
  const blades = new Set<InstanceType<Three['Texture']>['source']>();
  root.traverse(object => {
    if (!(object instanceof THREE.Mesh)) return;
    for (const material of Array.isArray(object.material) ? object.material : [object.material]) {
      // A blade's picture is kept as it is even where another material uses it too (the loader shares one picture)
      const uniforms = (material as { uniforms?: Record<string, { value: unknown }> }).uniforms ?? {};
      for (const { value } of Object.values(uniforms))
        if (value instanceof THREE.Texture) blades.add(value.source);
      if (material instanceof THREE.ShaderMaterial) continue;
      for (const value of Object.values(material))
        if (value instanceof THREE.Texture) found.add(value.source);
    }
  });
  for (const source of blades) found.delete(source);
  return found;
};

/**
 * About how much graphics memory the model's pictures take, in megabytes: each picture once (shared ones too, the blade
 * shader's included), 4 bytes a texel and a third more for its mipmaps. For the logs, not exact: a compressed picture
 * takes less.
 */
export const textureMegabytes = (THREE: Three, root: InstanceType<Three['Object3D']>): number => {
  const seen = new Set<InstanceType<Three['Texture']>['source']>();
  const add = (value: unknown) => { if (value instanceof THREE.Texture) seen.add(value.source); };
  root.traverse(object => {
    if (!(object instanceof THREE.Mesh)) return;
    for (const material of Array.isArray(object.material) ? object.material : [object.material]) {
      for (const { value } of Object.values((material as { uniforms?: Record<string, { value: unknown }> }).uniforms ?? {})) add(value);
      for (const value of Object.values(material)) add(value);
    }
  });
  let bytes = 0;
  for (const source of seen) {
    const image = source.data as { width?: number, height?: number, depth?: number } | null;
    const [width, height] = (source as { uploadedSize?: [number, number] }).uploadedSize ?? [image?.width ?? 0, image?.height ?? 0];
    // An array texture's layers (the coating's swatches) each take as much
    bytes += width * height * (image?.depth ?? 1) * 4 * 4 / 3;
  }
  return bytes / 1048576;
};

/**
 * Scales each of the model's pictures larger than `size` down to it, before it is ever drawn, and lets go of the full
 * size one. Their data is kept as it is (no premultiplied alpha, no color conversion): many are masks and normals. A
 * picture that cannot be scaled (the browser short of memory) is kept as it is: the Spartan still stands.
 */
export const shrinkTextures = async (THREE: Three, root: InstanceType<Three['Object3D']>, size: number, log: Pick<AppLog, 'warn'>): Promise<void> => {
  await Promise.all([...sourcesOf(THREE, root)].map(async source => {
    const image = source.data as Picture | null;
    if (!image || (image.width <= size && image.height <= size)) return;
    const scale = size / Math.max(image.width, image.height);
    try {
      source.data = await createImageBitmap(image, {
        resizeWidth: Math.max(1, Math.round(image.width * scale)),
        resizeHeight: Math.max(1, Math.round(image.height * scale)),
        resizeQuality: 'high',
        premultiplyAlpha: 'none',
        colorSpaceConversion: 'none',
      });
    } catch (error) {
      log.warn('A Spartan\'s texture could not be scaled down; it is kept full size', error);
      return;
    }
    image.close?.();
    source.needsUpdate = true;
  }));
};

/**
 * Lets go of each picture's decoded copy (an ImageBitmap) once the GPU has its own: the browser kept both, and on an
 * integrated GPU they are the same memory. The copy closed is the one the picture has when it is uploaded, so one
 * scaled down before it is drawn (shrinkTextures) is the one let go of. Pictures that are no bitmap (a canvas the scene
 * draws on) are left alone.
 */
export const releaseDecodedPictures = (THREE: Three, root: InstanceType<Three['Object3D']>): void => {
  root.traverse(object => {
    if (!(object instanceof THREE.Mesh)) return;
    for (const material of Array.isArray(object.material) ? object.material : [object.material])
      for (const value of Object.values(material))
        if (value instanceof THREE.Texture) closeOnUpload(value);
  });
};

/** Lets go of a picture's decoded copy once it is on the GPU: the one it has then (a scaled one too). */
export const closeOnUpload = (texture: InstanceType<Three['Texture']>): void => {
  texture.onUpdate = (uploaded: InstanceType<Three['Texture']>) => {
    const data: unknown = uploaded.source.data;
    if (typeof ImageBitmap === 'undefined' || !(data instanceof ImageBitmap)) return;
    // Its size, for textureMegabytes: a closed bitmap reads 0 by 0
    (uploaded.source as { uploadedSize?: [number, number] }).uploadedSize = [data.width, data.height];
    data.close();
  };
};

/**
 * Lets every picture of the model be drawn with `anisotropy` samples where it is seen at a slant (a floor, the side of an
 * arm), so it stays sharp there instead of smearing. A blade's shader picture is left as it is.
 */
export const sharpenTextures = (THREE: Three, root: InstanceType<Three['Object3D']>, anisotropy: number): void => {
  root.traverse(object => {
    if (!(object instanceof THREE.Mesh)) return;
    for (const material of Array.isArray(object.material) ? object.material : [object.material]) {
      if (material instanceof THREE.ShaderMaterial) continue;
      for (const value of Object.values(material))
        if (value instanceof THREE.Texture) value.anisotropy = anisotropy;
    }
  });
};

/**
 * Where a skinned model is, as its bones place it. A skinned mesh is measured through its skeleton's matrices, which are
 * worked out only as a frame is drawn: before the first, they are all zero, and the box is not where the model stands.
 */
export const boundsOf = (THREE: Three, model: InstanceType<Three['Object3D']>): InstanceType<Three['Box3']> => {
  model.updateMatrixWorld(true);
  model.traverse(object => {
    if (!(object instanceof THREE.SkinnedMesh)) return;
    object.skeleton.update();
    object.computeBoundingBox();
  });
  return new THREE.Box3().setFromObject(model);
};
