import * as THREE from 'three';
import { webgl } from '@shared/testing/spartanModels';
import { applyInfiniteCoatings, joinCoatedParts, sharedPictures } from '../../players';
import { closeEnough } from './gameProbes';
import { castMoving, MOVER_LAYER } from './gameShadowKeep';
import { joinShapes, SHAPE, shapeOf } from './gameWhole';
import { Body, Crowd, makeCrowd } from './replayCrowd';
import { teamGlow } from './replayScene';
import { wearThruster } from './replayThruster';

describe('makeCrowd', () => {
  const COATING = 'PLAYGRIFBALL_infinite_coating';
  const some = (seed: number) => { const x = Math.sin(seed * 12.9898) * 43758.5453; return x - Math.floor(x); };
  const zone = (seed: number) => ({
    on: true, gradient: 100, normal: 101, gradientScale: [1, 2], normalScale: [2, 1], top: [some(seed), 0.5, 1], mid: [0.2, some(seed + 1), 0.6], bot: [0.1, 0, some(seed + 2)],
    roughness: 0.5, roughnessBlack: 0.1, roughnessWhite: 1, metallic: some(seed + 3), scratchColor: [1, 0.5, 0.5], scratchMetallic: 1, scratchRoughness: 0.4, emissive: 0,
  });
  const picture = async (index: number) => {
    const data = new Uint8ClampedArray(16 * 16 * 4).map((_, i) => (i % 4 === 3 ? 255 : Math.floor(64 + 128 * some(index * 1000 + i))));
    const texture = new THREE.Texture(await createImageBitmap(new ImageData(data, 16, 16)));
    texture.wrapS = texture.wrapT = THREE.RepeatWrapping;
    texture.needsUpdate = true;
    return texture;
  };
  const coated = (at: number) => {
    const material = new THREE.MeshStandardMaterial({ name: `coating:${at}` });
    material.userData['gltfExtensions'] = { [COATING]: {
      texCoord: 1, textures: { asg: at * 10, mask0: at * 10 + 1, normal: at * 10 + 2 }, density: [4, 2], offset: [0, 0.5], grime: 0.6, scratch: 0.7, ao: 1, detailNormals: true,
      zones: Array.from({ length: 8 }, (_, k) => zone(at * 100 + k * 10)),
    } };
    return material;
  };
  const square = (x: number, y: number) => {
    const made = new THREE.PlaneGeometry(0.5, 0.5).translate(x, y, 0);
    return made.setAttribute('uv1', made.getAttribute('uv').clone());
  };

  type Wear = (on: { model: THREE.Group, bones: THREE.Bone[] }) => void;
  /** A Spartan of two coated squares and a plain one, each on a bone of its own, and a weapon (a coated square and a plain one) on the second. */
  async function spartan(at: number, pictures: ReturnType<typeof sharedPictures>, wear?: Wear) {
    const model = new THREE.Group(), group = new THREE.Group(), bones = [new THREE.Bone(), new THREE.Bone()], weapon = new THREE.Group(), color = at ? '#ff8800' : '#0088ff';
    bones[0].add(bones[1]);
    bones[1].position.set(0.6, 0, 0);
    model.add(bones[0]);
    model.updateMatrixWorld(true);
    const skeleton = new THREE.Skeleton(bones);
    [coated(at), coated(2), new THREE.MeshStandardMaterial({ color: '#445566' })].forEach((material, part) => {
      const geometry = square(part === 1 ? 0.6 : 0, part === 2 ? 0.6 : 0), corners = geometry.getAttribute('position').count;
      geometry.setAttribute('skinIndex', new THREE.Uint8BufferAttribute(Array.from({ length: corners }, () => [Number(part === 1), 0, 0, 0]).flat(), 4));
      geometry.setAttribute('skinWeight', new THREE.Float32BufferAttribute(Array.from({ length: corners }, () => [1, 0, 0, 0]).flat(), 4));
      const mesh = new THREE.SkinnedMesh(geometry, material);
      mesh.frustumCulled = false;
      model.add(mesh);
      mesh.bind(skeleton);
    });
    weapon.userData['weapon'] = 'Gravity Hammer';
    weapon.position.set(0, 0.6, 0);
    weapon.add(new THREE.Mesh(square(0, 0), coated(3)), new THREE.Mesh(square(0, -0.1).scale(0.5, 0.5, 1).translate(0, 0, 0.1), new THREE.MeshStandardMaterial({ color: '#99aa22' })));
    bones[1].add(weapon);
    await applyInfiniteCoatings(THREE, model, picture, { warn: fail }, 1);
    await joinCoatedParts(THREE, model, () => false, pictures);
    wear?.({ model, bones });
    castMoving(model);
    joinShapes(THREE, model);
    teamGlow(THREE, model, color);
    group.add(model);
    group.position.set(at * 1.4 - 1.1, -0.4, 0);
    // Not as they were bound
    bones[1].rotation.z = 0.3;
    return { group, model, weapon, bones, color };
  }

  async function court(wear?: Wear) {
    const canvas = Object.assign(document.createElement('canvas'), { width: 160, height: 96 });
    const renderer = new THREE.WebGLRenderer({ canvas, preserveDrawingBuffer: true }), scene = new THREE.Scene(), camera = new THREE.PerspectiveCamera(40, 160 / 96, 0.1, 50), sun = new THREE.DirectionalLight(0xffffff, 2);
    const said: string[] = [];
    renderer.debug.onShaderError = (gl, program, vertex, fragment) => { said.push(`${gl.getShaderInfoLog(vertex)} ${gl.getShaderInfoLog(fragment)}`); };
    camera.position.z = 4;
    sun.position.set(1, 2, 3);
    const pictures = sharedPictures(THREE, renderer), players = [await spartan(0, pictures, wear), await spartan(1, pictures, wear)];
    scene.add(sun, new THREE.AmbientLight(0xffffff, 0.5), ...players.map(({ group }) => group));
    const drawn = () => {
      renderer.render(scene, camera);
      const pixels = new Uint8Array(160 * 96 * 4), gl = renderer.getContext();
      gl.readPixels(0, 0, 160, 96, gl.RGBA, gl.UNSIGNED_BYTE, pixels);
      return pixels;
    };
    const crowded = async (): Promise<Crowd> => {
      const made = (await makeCrowd(THREE, players.map(({ model, color }): Body => ({ model, color })), () => outline))!;
      made.close();
      scene.add(made.root);
      return made;
    };
    // Its own shader is the scene's to make (replayScene.ts): here the outline is not looked at
    const outline = new THREE.MeshBasicMaterial({ visible: false });
    for (const { group } of players) group.traverse(part => { if (part.name === 'team-glow') part.visible = false; });
    return { renderer, scene, players, drawn, crowded, said, end: () => { renderer.forceContextLoss(); renderer.dispose(); } };
  }
  const apart = (a: Uint8Array, b: Uint8Array) => a.filter((value, i) => Math.abs(value - b[i]) > 1).length;

  it('draws the very picture the bodies draw, in fewer drawings, whatever moves or hides', async () => {
    if (!webgl) { pending('This browser has no WebGL.'); return; }
    const { renderer, players: [one, two], drawn, crowded, said, end } = await court();
    const states: (() => void)[] = [
      () => undefined,
      () => { one.bones[0].rotation.z = -0.4; two.bones[1].rotation.z = 0.9; two.group.rotation.y = 0.5; },
      () => { one.weapon.visible = false; },
      () => { two.group.visible = false; one.weapon.visible = true; },
      () => { two.group.visible = true; two.weapon.scale.setScalar(0); },
    ];
    const by: Uint8Array[] = [];
    let crowd: Crowd | null = null;
    for (const state of states) {
      state();
      by.push(drawn());
    }
    const calls = renderer.info.render.calls;
    // From the start again
    one.bones[0].rotation.z = 0;
    two.bones[1].rotation.z = 0.3;
    two.group.rotation.y = 0;
    two.weapon.scale.setScalar(1);
    crowd = await crowded();
    states.forEach((state, at) => {
      state();
      expect(apart(drawn(), by[at])).withContext(`state ${at}`).toBeLessThan(12);
    });
    expect(new Set(by.map(pixels => pixels.join())).size).toBe(states.length);
    expect(renderer.info.render.calls).toBeLessThan(calls);
    expect(said).toEqual([]);
    crowd.open();
    expect(apart(drawn(), by.at(-1)!)).toBe(0);
    end();
  });

  it('stands in the bodies\' place in the shadow and the contact shading, and gives back what it took', async () => {
    if (!webgl) { pending('This browser has no WebGL.'); return; }
    const { scene, players: [one, two], crowded, drawn, end } = await court();
    const own = () => { const found: THREE.Object3D[] = []; one.model.traverse(part => { if ((part as THREE.Mesh).isMesh) found.push(part); }); return found; };
    const before = own().length;
    const crowd = await crowded();

    expect(own()).toEqual([]);
    const shape = crowd.root.children.find(part => part.name === SHAPE) as THREE.SkinnedMesh, lit = crowd.root.children.filter(part => part.name !== SHAPE && part.name !== 'team-glow');
    expect(shape.layers.mask).toBe(1 << MOVER_LAYER);
    expect(lit.map(shapeOf)).toEqual(lit.map(() => shape));
    const all = shape.geometry.index!.count;
    crowd.only([two.group]);
    expect([shape.geometry.drawRange.start, shape.geometry.drawRange.count]).toEqual([all / 2, all / 2]);
    crowd.only([]);
    expect(shape.geometry.drawRange.count).toBe(0);
    crowd.only(null);
    expect([shape.geometry.drawRange.start, shape.geometry.drawRange.count]).toEqual([0, all]);
    const outline = crowd.root.children.find(part => part.name === 'team-glow')!;
    crowd.outlines(false);
    expect(crowd.root.children.filter(part => part.name === 'team-glow').map(part => part.visible)).toEqual([false]);

    // What nobody shown is in is not drawn at all: the plain part of a hidden body, which is a mesh of its own
    const drawnNow = () => { crowd.look(); return crowd.root.children.filter(part => part.visible).length; };
    const whole = drawnNow();
    one.group.visible = false;
    expect(drawnNow()).toBeLessThan(whole);
    two.group.visible = false;
    expect(drawnNow()).toBe(0);
    one.group.visible = two.group.visible = true;
    expect(drawnNow()).toBe(whole);
    expect(outline.visible).toBeFalse();

    // A newer render of the first comes: its body has its meshes again, and goes
    crowd.give(one.model);
    expect(own()).toHaveSize(before);
    one.group.remove(one.model);
    const left = drawn();
    scene.remove(one.group);
    expect(apart(drawn(), left)).toBe(0);
    crowd.open();
    expect(crowd.root.parent).toBeNull();
    end();
  });

  it('draws every Thruster in one drawing, in the shape and the outline too, on the back and where it falls', async () => {
    if (!webgl) { pending('This browser has no WebGL.'); return; }
    const thruster = new THREE.Mesh(new THREE.BoxGeometry(0.3, 0.2, 0.2), new THREE.MeshStandardMaterial({ color: '#667733' }));
    const { players, drawn, crowded, end } = await court(({ model, bones }) => {
      bones[0].name = 'b_pelvis';
      wearThruster(THREE, model, thruster);
    });
    const nodes = players.map(({ model }) => model.getObjectByName('thruster')!), worn = drawn();
    const fall = () => {
      nodes[0].position.set(0, -0.6, 0.3);
      nodes[1].visible = false;
    };
    fall();
    const fallen = drawn();
    nodes[1].visible = true;
    nodes[0].position.copy(nodes[1].position);
    expect(apart(worn, fallen)).toBeGreaterThan(100);

    const crowd = await crowded(), both = 2 * thruster.geometry.index!.count, drawnWith = crowd.root.children.filter(part => (part as THREE.Mesh).material === thruster.material) as THREE.Mesh[];
    expect(drawnWith.map(({ geometry }) => geometry.index!.count)).toEqual([both]);
    // Its corners are in what stands for the bodies in the shadow
    expect(shapeOf(drawnWith[0])).toBe(crowd.root.children.find(part => part.name === SHAPE) as THREE.Mesh);
    expect(apart(drawn(), worn)).toBeLessThan(12);
    fall();
    expect(apart(drawn(), fallen)).toBeLessThan(12);
    end();
  });

  it('has every corner where its body has it, and those of what is hidden at one point, as the bodies move', async () => {
    // A graphics card that takes everything: where the corners are is asked of the meshes themselves
    const pictures = sharedPictures(THREE, { initTexture: () => undefined, copyTextureToTexture: () => undefined, getContext: () => ({ getParameter: () => 256 }) });
    const scene = new THREE.Scene(), players = [await spartan(0, pictures), await spartan(1, pictures)], [one, two] = players, at = new THREE.Vector3();
    scene.add(...players.map(({ group }) => group));
    const isLit = (part: THREE.Object3D): part is THREE.Mesh => (part as THREE.Mesh).isMesh && part.name !== 'team-glow' && part.name !== SHAPE;
    const cornersOf = (mesh: THREE.Mesh) => Array.from({ length: mesh.geometry.getAttribute('position').count }, (_, i) => mesh.getVertexPosition(i, at).applyMatrix4(mesh.matrixWorld).toArray().map(n => (Math.round(n * 1000) / 1000 + 0).toFixed(3)).join());
    const own = players.flatMap(({ group }) => { const found: THREE.Mesh[] = []; group.traverse(part => { if (isLit(part)) found.push(part); }); return found.map(mesh => ({ mesh, holder: mesh.parent! })); });
    const shown = (part: THREE.Object3D | null): boolean => !part || (part.visible && shown(part.parent));
    /** Where the bodies' own meshes would have every corner that shows. */
    const expected = () => {
      scene.updateMatrixWorld(true);
      return own.filter(({ holder }) => shown(holder)).flatMap(({ mesh, holder }) => {
        // Off its body, a mesh is still told where it would be
        mesh.updateMatrix();
        mesh.matrixWorld.multiplyMatrices(holder.matrixWorld, mesh.matrix);
        if ((mesh as THREE.SkinnedMesh).isSkinnedMesh) (mesh as THREE.SkinnedMesh).bindMatrixInverse.copy(mesh.matrixWorld).invert();
        return cornersOf(mesh);
      }).sort((a, b) => a.localeCompare(b));
    };
    const before = expected();
    const crowd = (await makeCrowd(THREE, players.map(({ model, color }): Body => ({ model, color })), () => new THREE.MeshBasicMaterial()))!;
    crowd.close();
    scene.add(crowd.root);
    const lit = crowd.root.children.filter(isLit) as THREE.SkinnedMesh[], [{ skeleton }] = lit;
    /** Where the crowd has them; what is hidden is at the origin. */
    const drawn = () => {
      scene.updateMatrixWorld(true);
      skeleton.update();
      return lit.flatMap(mesh => Array.from({ length: mesh.geometry.getAttribute('position').count }, (_, i) => {
        // As the shader has it, from the very matrices that are sent
        const own4 = new THREE.Vector4(), sum = new THREE.Vector4(0, 0, 0, 0), bone = new THREE.Matrix4(), { skinIndex, skinWeight, position } = mesh.geometry.attributes;
        for (let k = 0; k < 4; k++) sum.addScaledVector(own4.set(position.getX(i), position.getY(i), position.getZ(i), 1).applyMatrix4(bone.fromArray(skeleton.boneMatrices!, skinIndex.getComponent(i, k) * 16)), skinWeight.getComponent(i, k));
        return [sum.x, sum.y, sum.z].map(n => (Math.round(n * 1000) / 1000 + 0).toFixed(3)).join();
      })).filter(corner => corner !== '0.000,0.000,0.000').sort((a, b) => a.localeCompare(b));
    };
    expect(before).toHaveSize(40);
    expect(drawn()).toEqual(before);
    // The coatings of both are one material, and every corner says which of its parts it is of
    const joined = lit.find(mesh => mesh.geometry.hasAttribute('coatedPart'))!, look = joined.material as THREE.MeshStandardMaterial;
    expect(new Set(joined.geometry.getAttribute('coatedPart').array).size).toBe(look.userData['coatedParts'] as number);

    one.bones[0].rotation.z = -0.4;
    two.group.position.y = 0.7;
    two.bones[1].rotation.z = 0.9;
    expect(drawn()).toEqual(expected());
    one.weapon.visible = false;
    two.group.visible = false;
    expect(expected()).toHaveSize(12);
    expect(drawn()).toEqual(expected());

    // Sent to the card once a frame, and the corners kept only until they are there
    skeleton.computeBoneTexture();
    const { version } = skeleton.boneTexture!;
    skeleton.update();
    expect(skeleton.boneTexture!.version).toBe(version + 1);
    for (const mesh of lit) for (const attribute of [...Object.values(mesh.geometry.attributes), mesh.geometry.index!] as THREE.BufferAttribute[]) {
      attribute.onUploadCallback();
      expect(attribute.array).toBeNull();
    }
    // A court that comes later measures all that is in the scene: these as if their numbers were there still
    for (const mesh of crowd.root.children as THREE.SkinnedMesh[]) {
      expect(closeEnough(THREE, mesh, 100)).withContext(mesh.name).toBeTrue();
      expect(mesh.geometry.boundingSphere!.radius).withContext(mesh.name).toBeGreaterThan(0);
    }

    // The shape is drawn of those a shadow map reaches
    const shape = crowd.root.children.find(part => part.name === SHAPE) as THREE.SkinnedMesh, all = shape.geometry.index!.count;
    crowd.only([two.group]);
    expect([shape.geometry.drawRange.start, shape.geometry.drawRange.count]).toEqual([all / 2, all / 2]);
    crowd.only([]);
    expect(shape.geometry.drawRange.count).toBe(0);
    crowd.only(null);
    expect(shape.geometry.drawRange.count).toBe(all);

    const freed = jasmine.createSpy('numbers');
    (look as unknown as { uniforms: Record<string, { value: THREE.Texture }> }).uniforms['cNumbers'].value.addEventListener('dispose', freed);
    crowd.open();
    expect(freed).toHaveBeenCalledTimes(1);
    expect(own.every(({ mesh, holder }) => mesh.parent === holder)).toBeTrue();
  });

  it('leaves on the body what moves and hides by itself: a weapon that is one mesh, whatever hangs on a bone alone', async () => {
    const solid = () => new THREE.Mesh(new THREE.BoxGeometry(), new THREE.MeshStandardMaterial());
    const scene = new THREE.Scene(), model = new THREE.Group(), grip = new THREE.Group(), bone = new THREE.Bone(), [body, hammer, sword, worn] = [solid(), solid(), solid(), solid()];
    hammer.userData['weapon'] = 'Gravity Hammer';
    sword.userData['weapon'] = 'Energy Sword';
    sword.visible = false;
    grip.add(hammer, sword);
    bone.add(worn);
    model.add(body, grip, bone);
    scene.add(model);
    castMoving(model);
    teamGlow(THREE, model, '#fff');
    const crowd = (await makeCrowd(THREE, [{ model, color: '#fff' }], () => new THREE.MeshBasicMaterial()))!;
    crowd.close();
    scene.add(crowd.root);
    crowd.look();
    const meshes = () => { const found: THREE.Object3D[] = []; scene.traverseVisible(part => { if ((part as THREE.Mesh).isMesh && part.name === '') found.push(part); }); return found; };
    const joined = crowd.root.children.find(part => part.name === '');
    expect(meshes()).toEqual([hammer, worn, joined!]);

    // Changed for the other, the very same frame has it so
    hammer.visible = false;
    sword.visible = true;
    crowd.look();
    expect(meshes()).toEqual([sword, worn, joined!]);
    crowd.open();
    expect(body.parent).toBe(model);
  });

  it('is none of nobody, of a body without outlines, or once the scene has gone', async () => {
    const look = () => new THREE.MeshBasicMaterial();
    expect(await makeCrowd(THREE, [], look)).toBeNull();
    const model = new THREE.Group().add(new THREE.Mesh(new THREE.BoxGeometry(), new THREE.MeshStandardMaterial()));
    castMoving(model);
    expect(await makeCrowd(THREE, [{ model, color: '#fff' }], look)).toBeNull();
    teamGlow(THREE, model, '#fff');
    expect(await makeCrowd(THREE, [{ model, color: '#fff' }], look, () => true)).toBeNull();
    expect((await makeCrowd(THREE, [{ model, color: '#fff' }], look))!.bodies).toHaveSize(1);
    expect(model.children).toHaveSize(1);
  });
});
