import { pictureStore, type PictureStore } from './pictureStore';

type Texture = InstanceType<typeof import('three')['Texture']>;

/** What is used of GLTFLoader's parser. */
export interface ModelParser {
  json: unknown;
  getDependency(type: 'texture', index: number): Promise<Texture>;
}

interface SharingModel {
  images?: { uri?: string }[];
  textures?: { source?: number, extensions?: { EXT_texture_webp?: { source: number } } }[];
}

/** The id in the address of a picture that Spartans share (the server's SpartanModelPictures); null for any other. */
const sharedId = (uri: string | undefined): string | null => /\/spartan-pictures\/([0-9a-f]{32})$/.exec(uri ?? '')?.[1] ?? null;

/**
 * Loads a model's textures, by index, for its coatings: the pictures it names instead of holding come from the page's store, all
 * at once in a request or a few. The loader makes the textures as ever, from those pictures. A model that holds its
 * pictures itself (one kept before they were shared, a court) loads as it always did.
 */
export const sharedTextures = (parser: ModelParser, store: PictureStore = pictureStore): ((index: number) => Promise<Texture>) => {
  const { images = [], textures = [] } = parser.json as SharingModel;
  const ids = images.map(image => sharedId(image.uri));
  let ready: Promise<void> | null = null;
  // One that is gone keeps its address: its load fails, and the baked look stays
  const fetchAll = async () => {
    const found = await store.get(ids.filter(id => id !== null));
    images.forEach((image, i) => {
      const picture = ids[i] === null ? undefined : found.get(ids[i]);
      if (picture) image.uri = URL.createObjectURL(picture);
    });
  };
  return async index => {
    const image = textures[index]?.extensions?.EXT_texture_webp?.source ?? textures[index]?.source ?? -1;
    if ((ids[image] ?? null) === null) return parser.getDependency('texture', index);
    ready ??= fetchAll();
    await ready;
    const texture = await parser.getDependency('texture', index);
    // The loader keeps the decoded picture for the model's other textures of it
    if (images[image].uri?.startsWith('blob:')) URL.revokeObjectURL(images[image].uri);
    return texture;
  };
};
