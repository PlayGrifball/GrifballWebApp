import { INFINITE_COATING_EXTENSION, type CoatingExtension } from './infiniteCoating';
import { pictureStore, type PictureStore } from './pictureStore';
import type { SceneGraphics } from './sceneGraphics';
import { closeOnUpload } from './spartanModel';

type Texture = InstanceType<typeof import('three')['Texture']>;

interface SharingModel {
  images?: { uri?: string }[];
  textures?: { source?: number, sampler?: number, extensions?: { EXT_texture_webp?: { source: number } } }[];
  samplers?: object[];
  materials?: { extensions?: Record<string, unknown> }[];
}

/** What is used of GLTFLoader's parser. */
export interface ModelParser {
  json: unknown;
  getDependency(type: 'texture', index: number): Promise<Texture>;
}

/** The id in the address of a picture that Spartans share (the server's SpartanModelPictures); null for any other. */
const sharedId = (uri: string | undefined): string | null => /\/spartan-pictures\/([0-9a-f]{32})$/.exec(uri ?? '')?.[1] ?? null;

/** The textures its coatings show whole (a part's masks and normals), not stacked into an array as the swatches are. */
const partTextures = (model: SharingModel): Set<number> => new Set((model.materials ?? [])
  .map(m => m.extensions?.[INFINITE_COATING_EXTENSION] as CoatingExtension | undefined)
  .flatMap(ext => (ext ? Object.values(ext.textures) : [])));

/**
 * The textures of the models one scene shows, for their coatings. The pictures a model names instead of holding come from
 * the page's store in a few requests, and a part's picture that several models show is on the graphics card once: the
 * textures share one source, which three.js uploads once and lets go of with the last of them. One per scene: a
 * picture's decoded copy is gone once the scene's own graphics have it. A model that holds its pictures itself (one rendered
 * before they were shared, a court) loads as it always did.
 */
export const createSharedTextures = ({ renderer, anisotropy }: Pick<SceneGraphics, 'anisotropy'> & { renderer: Pick<SceneGraphics['renderer'], 'initTexture'> }, store: PictureStore = pictureStore) => {
  /**
   * The first texture made of each picture, which the others are copies of, and how many of those are in use. The first is
   * never drawn: it keeps the picture on the card while any copy is wanted, drawn yet or not (the old model of a Spartan
   * goes before the new one is first drawn).
   */
  const shown = new Map<string, { first: Promise<Texture>, users: number }>();

  const first = async (loading: Promise<Texture>): Promise<Texture> => {
    const texture = await loading;
    // As the coatings draw it: with other settings the card would hold it once more
    texture.anisotropy = anisotropy;
    closeOnUpload(texture);
    renderer.initTexture?.(texture);
    return texture;
  };

  const share = async (key: string, load: () => Promise<Texture>): Promise<Texture> => {
    const entry = shown.get(key) ?? { first: first(load()), users: 0 };
    shown.set(key, entry);
    entry.users++;
    const leave = () => {
      if (--entry.users > 0) return;
      shown.delete(key);
      entry.first.then(texture => texture.dispose(), () => undefined);
    };
    try {
      const kept = await entry.first;
      // A copy asks the card for the picture again, from a decoded one already let go of: what is there stays as it is
      const { version } = kept.source;
      const mine = kept.clone();
      kept.source.version = version;
      const onDispose = () => {
        mine.removeEventListener('dispose', onDispose);
        leave();
      };
      mine.addEventListener('dispose', onDispose);
      return mine;
    } catch (error) {
      leave();
      throw error;
    }
  };

  return {
    /** Loads the textures of one model, by index. */
    of(parser: ModelParser): (index: number) => Promise<Texture> {
      const model = parser.json as SharingModel;
      const images = model.images ?? [];
      const ids = images.map(image => sharedId(image.uri));
      const parts = partTextures(model);
      let ready: Promise<void> | null = null;
      // Every shared picture of the model at once. One that is gone keeps its address: its load fails, and the baked look stays
      const fetchAll = async () => {
        const found = await store.get(ids.filter(id => id !== null));
        images.forEach((image, i) => {
          const picture = ids[i] === null ? undefined : found.get(ids[i]);
          if (picture) image.uri = URL.createObjectURL(picture);
        });
      };
      const load = async (index: number, image: number) => {
        ready ??= fetchAll();
        await ready;
        const texture = await parser.getDependency('texture', index);
        // The loader keeps the decoded picture for the model's other textures of it
        if (images[image].uri?.startsWith('blob:')) URL.revokeObjectURL(images[image].uri);
        return texture;
      };
      return index => {
        const texture = model.textures?.[index];
        const image = texture?.extensions?.EXT_texture_webp?.source ?? texture?.source ?? -1;
        const id = ids[image] ?? null;
        if (id === null) return parser.getDependency('texture', index);
        if (!parts.has(index)) return load(index, image);
        return share(id + JSON.stringify(model.samplers?.[texture?.sampler ?? -1] ?? null), () => load(index, image));
      };
    },
  };
};
