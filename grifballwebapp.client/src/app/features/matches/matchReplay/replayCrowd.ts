/**
 * All the Spartans of a replay in a few drawings. Each body is a mesh for each size of its coatings' pictures, a shape for
 * its shadow and its contact shading, and an outline, all on a skeleton of its own: eight bodies were a hundred drawings a
 * frame. Their pictures are in arrays they share (sharedPictures.ts), so here the meshes of one kind are one mesh, the
 * shapes one shape, the outlines one outline, all on one list of bones, sent to the graphics card once a frame.
 *
 * Whatever moves a Spartan goes on as it did: the list reads each model's own bones, and the nodes its weapons hang on, as
 * they stand when the frame is drawn. What is hidden, itself or by anything above it, has its bones shrunk to nothing.
 * What is seen through (a sword's blade) stays where it is, on its model, and so does a mesh that is moved or hidden itself.
 */
import { coatedCrowd, coatedKind } from '../../players';
import { MOVER_LAYER } from './gameShadowKeep';
import { setShape, SHAPE, shapeOf } from './gameWhole';

type Three = typeof import('three');
type Object3D = InstanceType<Three['Object3D']>;
type Mesh = InstanceType<Three['Mesh']>;
type SkinnedMesh = InstanceType<Three['SkinnedMesh']>;
type Geometry = Mesh['geometry'];
type Attribute = InstanceType<Three['BufferAttribute']>;
type Matrix4 = InstanceType<Three['Matrix4']>;
type Material = InstanceType<Three['Material']>;
type Numbers = Float32Array | Int8Array | Int16Array | Uint8Array | Uint16Array;

/** A Spartan as it stands in the scene, and the color of its outline. */
export interface Body { model: Object3D, color: string }
export interface Crowd {
  /** What is drawn in the bodies' place, to be put in the scene itself. */
  root: Object3D;
  bodies: readonly Body[];
  /** Takes the meshes it stands for off the bodies: from now on the crowd's are drawn. */
  close(): void;
  /** Gives the bodies their own meshes back and lets go of the crowd's. */
  open(): void;
  /** Gives one body its own back, which is about to go: the crowd draws the others. */
  give(model: Object3D): void;
  outlines(on: boolean): void;
  /** Has the meshes drawn that something shown now is in, and no others: to be called once a frame, before anything is drawn. */
  look(): void;
  /** Has the shape drawn of the bodies under these alone, and of those listed between them; null for all. */
  only(holders: readonly Object3D[] | null): void;
}

/** One of a body's meshes, what it hangs on, and which body that is. */
interface Piece extends Body { mesh: Mesh, holder: Object3D }
interface Range { start: number, count: number }
/** Corners of many pieces: where each piece's begin, how many it has, and its part of the index. */
interface Gathered { geometry: Geometry, starts: readonly number[], counts: readonly number[], ranges: readonly Range[] }
/** What a shape has of its pieces' corners. */
const SHAPED = ['position', 'normal'];

/** Says of a node whether it is in the scene with nothing above it hidden. Each is looked at once: made anew for each time things may have changed. */
function shownNow(): (holder: Object3D) => boolean {
  const seen = new Map<Object3D, boolean>();
  const shown = (holder: Object3D): boolean => {
    let is = seen.get(holder);
    if (is === undefined) {
      is = holder.visible && (holder.parent ? shown(holder.parent) : (holder as { isScene?: boolean }).isScene === true);
      seen.set(holder, is);
    }
    return is;
  };
  return shown;
}

/** The bones of a crowd: what each follows, what a corner is put through before it, and what hides it. */
function boneList(THREE: Three) {
  const sources: Object3D[] = [], before: Matrix4[] = [], holders: Object3D[] = [], known = new Map<string, number>();
  return {
    /** Which bone of the list does to a corner what `source` does after `first`, hidden with `holder`. */
    at(source: Object3D, first: Matrix4, holder: Object3D): number {
      const key = [source.id, holder.id, ...first.elements].join(), had = known.get(key);
      if (had !== undefined) return had;
      known.set(key, sources.length);
      sources.push(source);
      before.push(first);
      holders.push(holder);
      return sources.length - 1;
    },
    skeleton() {
      const skeleton = new THREE.Skeleton(sources as InstanceType<Three['Bone']>[], before), place = new THREE.Matrix4();
      skeleton.update = () => {
        const to = skeleton.boneMatrices as Float32Array, shown = shownNow();
        sources.forEach((source, bone) => {
          if (shown(holders[bone])) place.multiplyMatrices(source.matrixWorld, before[bone]).toArray(to, bone * 16);
          else to.fill(0, bone * 16, bone * 16 + 16);
        });
        if (skeleton.boneTexture) skeleton.boneTexture.needsUpdate = true;
      };
      return skeleton;
    },
  };
}
type BoneList = ReturnType<typeof boneList>;

const pause = () => new Promise<void>(resolve => { setTimeout(resolve); });
const isSkinned = (mesh: Mesh): mesh is SkinnedMesh => (mesh as SkinnedMesh).isSkinnedMesh;
const ownNames = (geometry: Geometry) => Object.keys(geometry.attributes).filter(name => !name.startsWith('skin')).sort((a, b) => a.localeCompare(b));
/** How a geometry's corners are kept, its bones aside. */
const formOf = (geometry: Geometry, names = ownNames(geometry)) =>
  names.map(name => { const { array, itemSize, normalized } = geometry.getAttribute(name); return `${name}:${array.constructor.name}${itemSize}${normalized}`; }).join();

/** Which bone of the list a corner's `k`th is. A mesh without bones follows what it hangs on. */
function bonesOf(THREE: Three, { mesh, holder }: Piece, bones: BoneList): (corner: number, k: number) => [bone: number, weight: number] {
  if (!isSkinned(mesh)) {
    const only = bones.at(holder, mesh.matrix.clone(), holder);
    return (_, k) => (k === 0 ? [only, 1] : [only, 0]);
  }
  // Only the bones its corners ask for: a third of a Spartan's move nothing one sees
  const { skeleton, bindMatrix, geometry } = mesh, own = new Map<number, number>(), index = geometry.getAttribute('skinIndex'), weights = geometry.getAttribute('skinWeight');
  return (corner, k) => {
    const weight = weights.getComponent(corner, k);
    if (weight === 0) return [0, 0];
    const bone = index.getComponent(corner, k);
    let at = own.get(bone);
    if (at === undefined) {
      at = bones.at(skeleton.bones[bone], new THREE.Matrix4().multiplyMatrices(skeleton.boneInverses[bone], bindMatrix), holder);
      own.set(bone, at);
    }
    return [at, weight];
  };
}

/** How many corners a geometry's triangles have, listed or one after another. */
const listedIn = (geometry: Geometry): number => geometry.index?.count ?? geometry.getAttribute('position').count;

/** Copies an attribute's numbers as they are, from the corner `first` on. */
function copyRows(attribute: Attribute, out: Numbers, first: number) {
  // Its own numbers may stand in a longer row (padded to four bytes)
  const { itemSize, count } = attribute, { data, offset = 0 } = attribute as Attribute & { data?: { array: Numbers, stride: number }, offset?: number };
  const from = data?.array ?? (attribute.array as Numbers), stride = data?.stride ?? itemSize;
  for (let corner = 0; corner < count; corner++) for (let k = 0; k < itemSize; k++) out[(first + corner) * itemSize + k] = from[offset + corner * stride + k];
}

/** The pieces' corners one after another on the list's bones, with the attributes of these names. A pause after each. */
async function gather(THREE: Three, pieces: readonly Piece[], names: readonly string[], bones: BoneList): Promise<Gathered> {
  const counts = pieces.map(({ mesh }) => mesh.geometry.getAttribute('position').count), total = counts.reduce((a, b) => a + b, 0);
  const kept = names.map(name => {
    const { itemSize, normalized, array } = pieces[0].mesh.geometry.getAttribute(name);
    return { name, itemSize, normalized, out: new (array.constructor as new (length: number) => Numbers)(total * itemSize) };
  });
  const skinIndex = new Uint16Array(total * 4), skinWeight = new Float32Array(total * 4);
  const index = new Uint32Array(pieces.reduce((sum, { mesh }) => sum + listedIn(mesh.geometry), 0)), starts: number[] = [], ranges: Range[] = [];
  let first = 0, listed = 0;
  for (const [at, piece] of pieces.entries()) {
    const { geometry } = piece.mesh, boneOf = bonesOf(THREE, piece, bones), corners = geometry.index, count = listedIn(geometry);
    for (const { name, out } of kept) copyRows(geometry.getAttribute(name) as Attribute, out, first);
    for (let corner = 0; corner < counts[at]; corner++) for (let k = 0; k < 4; k++) [skinIndex[(first + corner) * 4 + k], skinWeight[(first + corner) * 4 + k]] = boneOf(corner, k);
    for (let i = 0; i < count; i++) index[listed + i] = first + (corners?.getX(i) ?? i);
    starts.push(first);
    ranges.push({ start: listed, count });
    first += counts[at];
    listed += count;
    await pause();
  }
  const made = new THREE.BufferGeometry();
  for (const { name, itemSize, normalized, out } of kept) made.setAttribute(name, new THREE.BufferAttribute(out, itemSize, normalized));
  made.setAttribute('skinIndex', new THREE.BufferAttribute(skinIndex, 4));
  made.setAttribute('skinWeight', new THREE.BufferAttribute(skinWeight, 4));
  made.setIndex(new THREE.BufferAttribute(index, 1));
  return { geometry: made, starts, counts, ranges };
}

/** Lets go of a geometry's numbers once they are on the graphics card: the bodies' own meshes have them too. */
function dropOnceSent(geometry: Geometry) {
  // Its size is worked out while they are there: a court that comes later asks it of all in the scene
  geometry.computeBoundingSphere();
  for (const attribute of [...Object.values(geometry.attributes), geometry.index!] as Attribute[]) attribute.onUpload(() => { (attribute as { array: unknown }).array = null; });
}

/** Whether a mesh is itself what is moved or hidden: a weapon that is one mesh, or what hangs on a bone alone (it may come off). The crowd goes by what a mesh hangs on. */
const byItself = (mesh: Mesh): boolean => !isSkinned(mesh) && (typeof mesh.userData['weapon'] === 'string' || (mesh.parent as { isBone?: boolean } | null)?.isBone === true);

/** What of a body the crowd draws: its solid meshes, and what stands for them in its shadow and outline. Null for one that stays as it is. */
function solidsOf(body: Body): { lit: Piece[], shapes: Piece[] } | null {
  const lit: Piece[] = [], units = new Set<Mesh>();
  let outlined = 0;
  const piece = (mesh: Mesh): Piece => ({ ...body, mesh, holder: mesh.parent! });
  body.model.traverse(part => {
    const mesh = part as Mesh, shape = shapeOf(mesh);
    if (mesh.name === 'team-glow') outlined++;
    if (!mesh.isMesh || mesh.name === 'team-glow' || mesh.name === SHAPE || !mesh.visible || byItself(mesh) || !(shape ?? mesh).layers.isEnabled(MOVER_LAYER)) return;
    lit.push(piece(mesh));
    units.add(shape ?? mesh);
  });
  // An older render, in more pieces than are outlined, is tinted instead: its materials are its own
  const shapes = [...units].map(piece), all = [...lit, ...shapes];
  return outlined < shapes.length || all.some(({ mesh: { geometry, material } }) => Array.isArray(material) || Object.keys(geometry.morphAttributes).length > 0 || !SHAPED.every(name => geometry.hasAttribute(name))) ? null : { lit, shapes };
}

/** The bodies' pieces by what they are drawn with: the lit ones by their kind, their shapes by how the corners are kept. */
function sorted(bodies: readonly Body[]) {
  const kinds = new Map<string, Piece[]>(), forms = new Map<string, Piece[]>(), replaced: Piece[] = [], within: Body[] = [];
  const put = (into: Map<string, Piece[]>, key: string, piece: Piece) => { into.set(key, [...(into.get(key) ?? []), piece]); };
  for (const body of bodies) {
    const solids = solidsOf(body);
    if (!solids) continue;
    within.push(body);
    replaced.push(...solids.lit, ...solids.shapes);
    // A part of no coating is drawn with those of its very material (all the Thrusters), on the same bones: its depth must be the shape's to the last digit
    for (const piece of solids.lit) put(kinds, [coatedKind(piece.mesh) ?? (piece.mesh.material as Material).uuid, formOf(piece.mesh.geometry)].join(), piece);
    for (const piece of solids.shapes) put(forms, formOf(piece.mesh.geometry, SHAPED), piece);
  }
  return { kinds, forms, replaced, within };
}

/** The very same corners with the color of each one's team. */
function outlineOf(THREE: Three, { geometry, starts, counts }: Gathered, pieces: readonly Piece[]): Geometry {
  const colors = new Uint16Array(geometry.getAttribute('position').count * 4), around = new THREE.BufferGeometry(), color = new THREE.Color();
  pieces.forEach((piece, at) => {
    const { r, g, b } = color.set(piece.color), own = [r, g, b, 1].map(part => Math.round(part * 65535));
    for (let corner = starts[at]; corner < starts[at] + counts[at]; corner++) colors.set(own, corner * 4);
  });
  for (const [name, attribute] of Object.entries(geometry.attributes)) around.setAttribute(name, attribute);
  around.setAttribute('color', new THREE.BufferAttribute(colors, 4, true));
  around.setIndex(geometry.index);
  return around;
}

/** The material of the pieces drawn as one, their corners told which of its parts they are of; null for a part of no coating. */
function coatedLook(THREE: Three, { geometry, starts, counts }: Gathered, pieces: readonly Piece[]): Material | null {
  if (!coatedKind(pieces[0].mesh)) return null;
  const { material, from } = coatedCrowd(THREE, pieces.map(({ mesh }) => mesh)), parts = geometry.getAttribute('coatedPart').array;
  starts.forEach((start, at) => { for (let corner = start; corner < start + counts[at]; corner++) parts[corner] += from[at]; });
  return material;
}

/** Makes the crowd of these bodies, a piece at a time with a pause after each; null when it has nothing to draw, or was `gone` meanwhile. */
export async function makeCrowd(THREE: Three, bodies: readonly Body[], outlineLook: () => Material, gone: () => boolean = () => false): Promise<Crowd | null> {
  const bones = boneList(THREE), root = new THREE.Group(), { kinds, forms, replaced, within } = sorted(bodies);
  root.name = 'crowd';
  const made: { mesh: SkinnedMesh, material: Material | null, pieces: readonly Piece[] }[] = [], outlines: Mesh[] = [], shapes: { geometry: Geometry, pieces: readonly Piece[], ranges: readonly Range[] }[] = [];
  /** `material` is the crowd's own, to let go of; null when it is a body's. */
  const add = (geometry: Geometry, look: Material, pieces: readonly Piece[], material: Material | null = look) => {
    const mesh = new THREE.SkinnedMesh(geometry, look);
    // Drawn wherever the bodies are; never measured by its corners, which are let go of
    mesh.frustumCulled = false;
    mesh.boundingSphere = new THREE.Sphere(undefined, Infinity);
    made.push({ mesh, material, pieces });
    root.add(mesh);
    return mesh;
  };
  const letGo = () => {
    for (const { mesh, material } of made) {
      mesh.geometry.dispose();
      if (!material) continue;
      for (const value of [...Object.values(material), ...Object.values((material as { uniforms?: Record<string, { value: unknown }> }).uniforms ?? {}).map(uniform => uniform.value)])
        if (value instanceof THREE.Texture) value.dispose();
      material.dispose();
    }
    made[0]?.mesh.skeleton?.dispose();
  };

  const shapeFor = new Map<string, Mesh>();
  // Never drawn with: every drawing of a shape has a material of its own
  const unlit = new THREE.ShaderMaterial({ side: THREE.DoubleSide });
  for (const [form, pieces] of forms) {
    if (gone()) break;
    const corners = await gather(THREE, pieces, SHAPED, bones), { geometry, ranges } = corners, shape = add(geometry, unlit, pieces);
    shape.name = SHAPE;
    shape.layers.set(MOVER_LAYER);
    shapeFor.set(form, shape);
    shapes.push({ geometry, pieces, ranges });
    const outline = add(outlineOf(THREE, corners, pieces), outlineLook(), pieces);
    outline.name = 'team-glow';
    outlines.push(outline);
  }
  for (const pieces of kinds.values()) {
    if (gone()) break;
    const [{ mesh: first }] = pieces, corners = await gather(THREE, pieces, ownNames(first.geometry), bones), coated = coatedLook(THREE, corners, pieces);
    const mesh = add(corners.geometry, coated ?? (first.material as Material), pieces, coated);
    mesh.name = first.name;
    mesh.receiveShadow = first.receiveShadow;
    setShape(mesh, shapeFor.get(formOf(corners.geometry, SHAPED)));
  }
  if (gone() || made.length === 0) {
    letGo();
    return null;
  }
  const skeleton = bones.skeleton(), still = new THREE.Matrix4();
  for (const { mesh } of made) {
    mesh.bind(skeleton, still);
    dropOnceSent(mesh.geometry);
  }

  let outlined = true;
  const give = (pieces: readonly Piece[]) => { for (const { mesh, holder } of pieces) holder.add(mesh); };
  return {
    root, bodies: within,
    close() {
      for (const { mesh } of replaced) {
        mesh.removeFromParent();
        // Its corners are kept, but not on the graphics card
        mesh.geometry.dispose();
      }
    },
    open() {
      root.removeFromParent();
      give(replaced.filter(({ mesh }) => !mesh.parent));
      letGo();
    },
    give(model) {
      give(replaced.filter(piece => piece.model === model));
    },
    outlines(on) {
      outlined = on;
      for (const outline of outlines) outline.visible = on;
    },
    look() {
      // Shrunk to nothing it would not be seen, but drawn all the same: a weapon put away, a body between two lives
      const shown = shownNow();
      for (const { mesh, pieces } of made) mesh.visible = (outlined || !outlines.includes(mesh)) && pieces.some(({ holder }) => shown(holder));
    },
    only(holders) {
      for (const { geometry, pieces, ranges } of shapes) {
        const asked = holders ? ranges.filter((_, at) => holders.some(holder => pieces[at].model === holder || pieces[at].model.parent === holder)) : ranges;
        const start = asked[0]?.start ?? 0, last = asked.at(-1);
        geometry.setDrawRange(start, last ? last.start + last.count - start : 0);
      }
    },
  };
}
