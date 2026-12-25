/**
 * What a frame's camera sees of the scene, looked up once. The theater draws its scene four times a frame (the contact
 * shading's depth, the court's depth, the solid pieces, what is see-through), and three.js goes through the whole of it
 * for each: 2,500 things on Sigma Stadium with eight Spartans, of which some 500 are in the view. Here one walk lists
 * those, in the scene's own order, and the four drawings go through the list.
 *
 * The list is given as a scene that is the real one in everything but its children (`scene`), so whatever draws or walks
 * a scene takes it. A piece is listed by three.js's own test (its layers, then its box or sphere against the view).
 */
type Three = typeof import('three');
type Object3D = InstanceType<Three['Object3D']>;
type Scene = InstanceType<Three['Scene']>;
type Camera = InstanceType<Three['Camera']>;
type Frustum = InstanceType<Three['Frustum']>;
type Skeleton = InstanceType<Three['Skeleton']>;

interface Part {
  visible: boolean, frustumCulled: boolean, layers: Object3D['layers'], children: Object3D[],
  isBone?: boolean, isLight?: boolean, isMesh?: boolean, isLine?: boolean, isPoints?: boolean, isSprite?: boolean, isInstancedMesh?: boolean,
  count?: number, skeleton?: Skeleton,
  intersectsFrustum?(frustum: Frustum): boolean,
}

/** Whether three.js would draw a thing for a camera of `layers` with the view `frustum`; a set drawn in one go with no copy left is not drawn. */
export function inView(part: Part, layers: Object3D['layers'], frustum: Frustum): boolean {
  if (!part.isMesh && !part.isLine && !part.isPoints && !part.isSprite) return false;
  if (!part.layers.test(layers) || (part.isInstancedMesh && part.count === 0)) return false;
  return !part.frustumCulled || !part.intersectsFrustum || part.intersectsFrustum(frustum);
}

const isMeshOn = (part: Object3D, layer: number): boolean => !!(part as unknown as Part).isMesh && part.layers.isEnabled(layer);

/** A scene's view (see the top): `see(camera, draw)` once a frame, with everything in its place. */
export function frameView(THREE: Three, scene: Scene) {
  const listed: Object3D[] = [];
  // Its lights, background, environment and the rest are read from the scene itself, as they are when they are asked for
  let drawing = false;
  const seen = Object.create(scene, { children: { get: () => (drawing ? listed : scene.children) } }) as Scene;
  const matrix = new THREE.Matrix4(), frustum = new THREE.Frustum();
  const none: Object3D[] = [];
  const holders: { part: Object3D, children: Object3D[] }[] = [];
  const posed = new WeakSet<Skeleton>();
  let frame = 0;

  /** A skeleton's bones are read once a frame: three.js reads them (and sends them to the graphics card) for each drawing. */
  const poseOnce = (skeleton: Skeleton) => {
    if (posed.has(skeleton)) return;
    posed.add(skeleton);
    const own = skeleton.update;
    let last = -1;
    skeleton.update = () => {
      if (last === frame) return;
      last = frame;
      own.call(skeleton);
    };
  };

  /** Bones that hold nothing to draw: half of what is in the scene with eight Spartans. What hangs on a bone is there when its model comes. */
  const bare = new WeakMap<Object3D, boolean>();
  const isBare = (bone: Object3D): boolean => {
    const known = bare.get(bone);
    if (known !== undefined) return known;
    let holds = false;
    bone.traverse(part => { holds ||= !(part as unknown as Part).isBone; });
    bare.set(bone, !holds);
    return !holds;
  };

  const walk = (part: Object3D, layers: Object3D['layers']) => {
    if (!part.visible) return;
    const drawn = part as unknown as Part;
    if (drawn.isBone && isBare(part)) return;
    if (drawn.skeleton) poseOnce(drawn.skeleton);
    const shown = drawn.isLight ? drawn.layers.test(layers) : inView(drawn, layers, frustum);
    if (shown) listed.push(part);
    for (const child of part.children) walk(child, layers);
    // What it holds is listed by itself: three.js would go down to it again from here
    if (shown && part.children.length > 0) holders.push({ part, children: part.children });
  };

  /** Adds what shows under a part and is on a layer; what such a thing holds is reached from it. */
  const listOn = (part: Object3D, layer: number, found: Object3D[]) => {
    if (!part.visible || ((part as unknown as Part).isBone && isBare(part))) return;
    if (isMeshOn(part, layer)) found.push(part);
    else for (const child of part.children) listOn(child, layer, found);
  };

  /** Lists by `gather`, and runs `draw` with `scene` (this one's) as the list. */
  const listing = <T>(gather: () => void, draw: () => T): T => {
    try {
      gather();
      for (const { part } of holders) part.children = none;
      drawing = true;
      return draw();
    } finally {
      drawing = false;
      for (const { part, children } of holders) part.children = children;
      holders.length = listed.length = 0;
    }
  };

  return {
    /** The scene as the camera sees it while `see` draws, and the whole of it at any other time. */
    scene: seen,
    /** Bones are read again from now on: to be called once a frame, before anything is drawn. */
    next() { frame++; },
    /** What shows under a part and is on a layer, wherever the camera looks: without the bones that hold nothing, which three.js would go through for each drawing. */
    on(part: Object3D, layer: number): Object3D[] {
      const found: Object3D[] = [];
      listOn(part, layer, found);
      return found;
    },
    /** Lists what `camera` sees and runs `draw`, which draws `scene` (this one's). */
    see<T>(camera: Camera, draw: () => T): T {
      frustum.setFromProjectionMatrix(matrix.multiplyMatrices(camera.projectionMatrix, camera.matrixWorldInverse), camera.coordinateSystem, camera.reversedDepth);
      return listing(() => walk(scene, camera.layers), draw);
    },
    /** Runs `draw` with `scene` (this one's) as its lights and one thing, wherever that is and whether it shows or not. */
    alone<T>(part: Object3D, camera: Camera, draw: () => T): T {
      const { visible, frustumCulled } = part, { mask } = part.layers;
      Object.assign(part, { visible: true, frustumCulled: false });
      part.layers.mask = camera.layers.mask;
      try {
        return listing(() => {
          scene.traverseVisible(light => { if ((light as unknown as Part).isLight && light.layers.test(camera.layers)) listed.push(light); });
          listed.push(part);
          if (part.children.length > 0) holders.push({ part, children: part.children });
        }, draw);
      } finally {
        Object.assign(part, { visible, frustumCulled });
        part.layers.mask = mask;
      }
    },
  };
}

export type FrameView = ReturnType<typeof frameView>;
