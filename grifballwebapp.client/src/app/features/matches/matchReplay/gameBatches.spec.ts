import * as THREE from 'three';
import { batchedShader, batchPieces, canBatch, only, partsTurned } from './gameBatches';
import { farCopies, setOfOne } from './gameFarCopies';
import { sameLooks } from './gameFewerShaders';
import { joinShader } from './shaderPatch';

describe('gameBatches', () => {
  /** A picture that has come and is not sent yet, `size` pixels a side. */
  const picture = (size = 4, name = 'picture') => {
    const made = new THREE.Texture({ width: size, height: size } as never);
    return Object.assign(made, { name, wrapS: THREE.RepeatWrapping, wrapT: THREE.RepeatWrapping, colorSpace: THREE.SRGBColorSpace, onUpdate: jasmine.createSpy(name) });
  };
  /** A triangle as a court's file keeps it: 16-bit places in rows of four, turns of 8 bits, with or without places on its picture. */
  const shape = (uv = true, turned = false) => {
    const made = new THREE.BufferGeometry();
    made.setAttribute('position', new THREE.InterleavedBufferAttribute(new THREE.InterleavedBuffer(new Int16Array([0, 0, 0, 9, 32767, 0, 0, 9, 0, 32767, 0, 9]), 4), 3, 0, true));
    made.setAttribute('normal', new THREE.InterleavedBufferAttribute(new THREE.InterleavedBuffer(new Int8Array([0, 0, 127, 9, 0, 0, 127, 9, 0, 0, 127, 9]), 4), 3, 0, true));
    if (uv) made.setAttribute('uv', new THREE.BufferAttribute(new Uint16Array([0, 0, 65535, 0, 0, 65535]), 2, true));
    made.setIndex(turned ? [0, 2, 1] : [0, 1, 2]);
    return made;
  };
  const look = (given: THREE.MeshStandardMaterialParameters = {}) => new THREE.MeshStandardMaterial({ side: THREE.DoubleSide, ...given });
  /** A court of still pieces, each a set as the replay has them, its looks with their white pictures. */
  const courtOf = (pieces: readonly { geometry?: THREE.BufferGeometry, material: THREE.MeshStandardMaterial, x?: number, scale?: number }[]) => {
    const court = new THREE.Group();
    court.position.y = -5;
    const sets = pieces.map(({ geometry = shape(), material, x = 0, scale = 1 }, n) => {
      const mesh = Object.assign(new THREE.Mesh(geometry, material), { name: `piece ${n}` });
      mesh.position.x = x;
      mesh.scale.x = scale;
      mesh.updateMatrix();
      mesh.matrixAutoUpdate = false;
      court.add(mesh);
      return setOfOne(THREE, mesh);
    });
    sameLooks(THREE, court);
    court.updateMatrixWorld(true);
    return { court, sets };
  };
  const rowsOf = (batch: THREE.BatchedMesh) => (batch.material as unknown as { uniforms: Record<string, { value: { image: { data: Float32Array, depth: number, width: number } } }> }).uniforms;

  it('draws pieces of one shader as one batch: each in its place, with its own color, roughness, glow, metal and pictures', () => {
    const [red, blue, glow] = [picture(4, 'red'), picture(4, 'blue'), picture(2, 'glow')];
    const { court, sets } = courtOf([
      { material: look({ map: red, color: 0xff0000, roughness: 0.25, metalness: 0.5 }), x: 1 },
      { material: look({ map: blue, emissiveMap: glow, emissive: 0xffffff, emissiveIntensity: 3 }), x: 2 },
      { material: look({ map: red }), geometry: shape(true, true), x: 3 },
      { material: look(), geometry: shape(false), x: 4 },
    ]);

    const made = batchPieces(THREE, court)!;

    expect(made.batches).toHaveSize(1);
    const [{ mesh, from }] = made.batches;
    expect(court.children).toEqual([mesh]);
    const at = new THREE.Matrix4();
    expect(sets.map(set => new THREE.Vector3().setFromMatrixPosition(mesh.getMatrixAt(from.get(set)!, at).premultiply(mesh.matrixWorld)).toArray())).toEqual([[1, -5, 0], [2, -5, 0], [3, -5, 0], [4, -5, 0]]);
    const { batchLooks, batchMaps, batchGlows } = rowsOf(mesh), row = (n: number) => [...batchLooks.value.image.data.subarray(from.get(sets[n])! * 12, from.get(sets[n])! * 12 + 10)];
    expect(row(0)).toEqual([1, 0, 0, 0.25, 0, 0, 0, 0.5, 0, -1]);
    expect(row(1)).toEqual([1, 1, 1, 1, 3, 3, 3, 0, 1, 0]);
    // The same picture is one layer; none is -1
    expect([row(2)[8], row(3)[8], row(3)[9]]).toEqual([0, -1, -1]);
    expect([batchMaps.value.image, batchGlows.value.image].map(({ width, depth }) => [width, depth])).toEqual([[4, 2], [2, 1]]);
    // The corners are the file's, whatever row they stood in
    expect([...(mesh.geometry.getAttribute('position').array.slice(0, 12))]).toEqual([0, 0, 0, 0, 32767, 0, 0, 0, 0, 32767, 0, 0]);
    expect((mesh.material as THREE.MeshStandardMaterial).map!.name).toBe('white');
  });

  it('fills the arrays with the pictures one by one, the smaller copies made with the last, and lets each go but one that is shown elsewhere', () => {
    const [own, shared] = [picture(4, 'own'), picture(4, 'shared')], copied: unknown[] = [];
    // A picture that is a piece's color and its glow is sent twice before it goes
    const { court } = courtOf([own, shared, own, shared].map((map, x) => ({ material: look({ map, emissiveMap: x === 0 ? map : null }), x })));
    court.add(new THREE.Mesh(shape(), new THREE.MeshStandardMaterial({ map: shared, transparent: true })));
    const renderer = { copyTextureToTexture: (from: THREE.Texture, to: THREE.Texture, _: null, { z }: { z: number }) => { copied.push([from.name, z, to.mipmapsAutoUpdate, own.onUpdate.calls.count()]); } };

    const made = batchPieces(THREE, court)!;
    const jobs = made.jobs(renderer);
    expect(copied).toEqual([]);
    for (const job of jobs) job();

    expect(copied).toEqual([['own', 0, false, 0], ['shared', 1, true, 0], ['own', 0, true, 0]]);
    expect(own.onUpdate).toHaveBeenCalledOnceWith(own as never);
    expect(shared.onUpdate).not.toHaveBeenCalled();
  });

  it('puts pictures of another size in another batch, and a piece without one in any', () => {
    const { court } = courtOf([4, 4, 4, 8, 8, 8, 8, 0].map((size, x) => ({ material: look(size ? { map: picture(size) } : {}), x })));

    const made = batchPieces(THREE, court)!;

    // Three of a size alone are not worth it: the one without a picture makes them four
    expect(made.batches.map(({ held }) => held.length)).toEqual([4, 4]);
  });

  it('leaves what is not like the rest: mirrored, see-through, coated, with a normal picture, on another layer, left out, or too few', () => {
    const coated = look(), pieces = [
      { material: look(), scale: -1 }, { material: look({ transparent: true }) }, { material: coated }, { material: look({ normalMap: picture() }) }, { material: look() }, { material: look() },
      ...[1, 2, 3, 4].map(x => ({ material: look(), x })),
    ];
    coated.userData['coated'] = true;
    const { court, sets } = courtOf(pieces);
    sets[4].layers.set(3);

    const [{ from }] = batchPieces(THREE, court, part => part === sets[5])!.batches;

    expect([...from.keys()]).toEqual(sets.slice(6));
    expect(court.children.slice(0, 6)).toEqual(sets.slice(0, 6));
    expect(batchPieces(THREE, court)).toBeNull();
  });

  it('leaves what its shader or its arrays cannot hold: other kinds of pictures, one read through other places or gone already, corners kept otherwise', () => {
    const own = picture(), gone = picture(0), aside = picture(), turned = picture(), floats = new THREE.BoxGeometry();
    aside.channel = 1;
    turned.repeat.set(2, 2);
    turned.updateMatrix();
    const odd = [{ lightMap: own }, { bumpMap: own }, { displacementMap: own }, { metalnessMap: own }, { map: gone }, { map: aside }, { emissiveMap: turned }].map(given => ({ material: look(given) }));
    const { court, sets } = courtOf([...odd, { material: look(), geometry: floats }, ...[1, 2, 3, 4].map(x => ({ material: look(), x }))]);

    const [{ from }] = batchPieces(THREE, court)!.batches;

    expect([...from.keys()]).toEqual(sets.slice(8));
  });

  it('takes a set\'s copies each where it stands, and a piece that is no set', () => {
    const { court } = courtOf([1, 2, 3].map(x => ({ material: look(), x }))), geometry = shape(), many = new THREE.InstancedMesh(geometry, (court.children[0] as THREE.Mesh).material, 2), alone = new THREE.Mesh(shape(), many.material);
    geometry.computeBoundingSphere();
    geometry.computeBoundingBox();
    many.setMatrixAt(0, new THREE.Matrix4().makeTranslation(7, 0, 0));
    many.setMatrixAt(1, new THREE.Matrix4().makeTranslation(8, 0, 0));
    alone.position.x = 9;
    for (const piece of [many, alone]) {
      piece.updateMatrix();
      piece.matrixAutoUpdate = false;
      court.add(piece);
    }

    const [{ mesh, from }] = batchPieces(THREE, court)!.batches, x = (piece: number) => new THREE.Vector3().setFromMatrixPosition(mesh.getMatrixAt(piece, new THREE.Matrix4())).x;

    expect(mesh.instanceCount).toBe(6);
    expect([x(from.get(many)!), x(from.get(many)! + 1), x(from.get(alone)!)]).toEqual([7, 8, 9]);
  });

  it('makes none when three.js\'s shader is another than it knows', () => {
    const { standard } = THREE.ShaderLib, { fragmentShader } = standard, { court } = courtOf([1, 2, 3, 4].map(x => ({ material: look(), x })));
    try {
      standard.fragmentShader = 'void main() {}';
      expect(batchPieces(THREE, court)).toBeNull();
    } finally {
      standard.fragmentShader = fragmentShader;
    }
    expect(court.children).toHaveSize(4);
  });

  it('draws the pieces in the order three.js did, by their materials, and only those in the view and not hidden', () => {
    const [first, second] = [look(), look()];
    const { court, sets } = courtOf([{ material: second, x: 0 }, { material: first, x: 0.5 }, { material: second, x: 900 }, { material: first, x: 0 }]);
    const { batches } = batchPieces(THREE, court)!, [{ mesh, from }] = batches, copies = farCopies(THREE, court, new Set(), batches), camera = new THREE.PerspectiveCamera(60, 1, 0.1, 50);
    camera.position.set(0, -5, 5);
    camera.updateMatrixWorld();
    const drawn = () => sets.filter(set => mesh.getVisibleAt(from.get(set)!)).map(set => sets.indexOf(set));

    expect([...from.keys()].map(set => sets.indexOf(set as THREE.InstancedMesh))).toEqual([1, 3, 0, 2]);
    copies.seenBy(camera);
    expect(drawn()).toEqual([0, 1, 3]);
    expect(copies.hide(sets[1], 0, true)).toBeTrue();
    copies.seenBy(camera);
    expect(drawn()).toEqual([0, 3]);
    // The sun sees all of them
    copies.all();
    expect(drawn()).toEqual([0, 1, 2, 3]);
    expect(copies.hide(new THREE.Mesh(), 0, true)).toBeFalse();
    const told = spyOn(mesh, 'setVisibleAt');
    only(batches[0], () => 1);
    expect(told).not.toHaveBeenCalled();
  });

  it('has pieces of one coated material that come and go as a batch of that material, drawn after the plain ones, and leaves a piece whose twin stays apart', () => {
    const housing = look(), apart = look(), both = shape();
    housing.userData['coated'] = apart.userData['coated'] = true;
    const { court, sets } = courtOf([
      ...[1, 2, 3, 4].map(x => ({ material: housing, geometry: both, x })), ...[1, 2, 3, 4, 5].map(x => ({ material: look(), geometry: both, x })), { material: apart, geometry: both, x: 5 },
    ]);
    const segment = new THREE.Group();

    const { batches, materials, jobs } = batchPieces(THREE, court, undefined, part => (sets.indexOf(part as THREE.InstancedMesh) < 4 ? segment : undefined))!, copied = jasmine.createSpy('copied');
    for (const job of jobs({ copyTextureToTexture: copied })) job();
    expect(copied).not.toHaveBeenCalled();

    // It has no pictures of its own to fill
    expect(batches).toHaveSize(2);
    const [plain, coated] = [0, 1].map(kind => batches.find(({ mesh }) => Number(mesh.material === housing) === kind)!);
    expect([...coated.from.keys()]).toEqual(sets.slice(0, 4));
    expect([...plain.from.keys()]).toEqual(sets.slice(4, 8));
    expect(materials).toEqual([plain.mesh.material as THREE.Material]);
    expect(plain.mesh.renderOrder).toBeLessThan(coated.mesh.renderOrder);
    // The one at the place of the coated piece that is in no batch, and that piece
    expect(court.children).toContain(sets[8]);
    expect(court.children).toContain(sets[9]);
    // Both are placed by the same numbers
    const at = (batch: typeof plain) => batch.mesh.getMatrixAt(2, new THREE.Matrix4()).elements;
    expect(at(plain)).toEqual(at(coated));
  });

  it('shows a part of what comes and goes while that is there, to the camera and to the sun', () => {
    const { court, sets } = courtOf([1, 2, 3, 4].map(x => ({ material: look(), x }))), segment = new THREE.Group();
    segment.visible = false;
    const { batches } = batchPieces(THREE, court, undefined, part => (sets.indexOf(part as THREE.InstancedMesh) > 1 ? segment : undefined))!, [{ mesh, from }] = batches;
    const drawn = () => sets.map(set => mesh.getVisibleAt(from.get(set)!)), copies = farCopies(THREE, court, new Set(), batches);

    expect(partsTurned(batches[0])).toBeTrue();
    copies.all();
    expect(drawn()).toEqual([true, true, false, false]);
    expect(partsTurned(batches[0])).toBeFalse();
    segment.visible = true;
    expect(partsTurned(batches[0])).toBeTrue();
    copies.all();
    expect(drawn()).toEqual([true, true, true, true]);
  });

  it('has the pieces\' own shader with all that joined it, reading each piece\'s numbers and pictures', () => {
    const material = look();
    joinShader(material, 'patched', shader => { shader.fragmentShader += '// patched'; });
    const { court } = courtOf([1, 2, 3, 4].map(x => ({ material, x })));

    const { materials: [made] } = batchPieces(THREE, court)!;
    const { vertexShader, fragmentShader } = THREE.ShaderLib.standard, shader = { uniforms: {} as Record<string, unknown>, vertexShader, fragmentShader };
    made.onBeforeCompile(shader as never, null as never);

    expect(made.customProgramCacheKey()).toMatch(/patched\|batch$/);
    expect(shader.fragmentShader).toContain('// patched');
    expect(shader.fragmentShader).not.toContain('uniform vec3 diffuse;');
    expect(shader.fragmentShader).toContain('texture( batchMaps');
    expect(shader.vertexShader).toContain('getIndirectIndex( gl_DrawID )');
    expect(Object.keys(shader.uniforms)).toEqual(['batchMaps', 'batchGlows', 'batchLooks']);
    // A shader it was not written against is left alone
    expect(batchedShader({ vertexShader, fragmentShader: 'void main() {}' })).toBeNull();
  });

  it('asks for a graphics card that draws a batch in one go', () => {
    const copyTextureToTexture = () => undefined;
    expect(canBatch({ copyTextureToTexture, extensions: { has: (name: string) => name === 'WEBGL_multi_draw' } })).toBeTrue();
    expect(canBatch({ copyTextureToTexture, extensions: { has: () => false } })).toBeFalse();
    expect(canBatch({ extensions: { has: () => true } })).toBeFalse();
    expect(canBatch(null)).toBeFalse();
  });
});
