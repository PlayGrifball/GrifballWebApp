import * as THREE from 'three';
import { BANNER_FRAGMENT, emblemCell, gameBanners, readGameBanners, spriteLight } from './gameBanner';

describe('gameBanner', () => {
  const uri = 'data:image/png;base64,iVBORw0KGgo=';
  const sprite = (more = {}) => ({ size: [0.2, 0.4], tint: 'team', stripes: [15, 25], levels: { black: 0, mid: 0.65, white: 1 }, intensity: [1, 9], whitePoint: [0.3, 0.9], cameraRange: [0.6, 2], paletteRate: 0.4, ...more });
  const environment = (more = {}) => ({
    teamBanner: {
      unitMeters: 3.048, sizeScale: 1.03, brightness: 0.5, panel: sprite(), emblem: sprite({ tint: 'white', levels: null, intensity: [2, 9], paletteRate: 0 }),
      teamColors: { 0: [0.07, 0.48, 0.99], 1: [0.99, 0.15, 0.15] },
      pictures: { panel: { uri }, stripes: { uri }, palette: { uri }, emblems: { uri, columns: 3, rows: 3, neutral: 8 } }, ...more,
    },
    teamBanners: [{ place: 2006, team: 0, position: [-1, 5, 34], up: [0, 1, 0], forward: [0, 0, -1] }, { place: 2007, team: 1, position: [1, 5, 34], up: [0, 1, 0], forward: [0, 0, -1] }],
  });
  /** A court with a banner's frame, its film, and a see-through piece that is no banner's. */
  const courtOf = () => {
    const named = (name: string, material: THREE.Material | THREE.Material[]) => {
      const mesh = new THREE.Mesh(new THREE.BufferGeometry(), material);
      mesh.name = name;
      return mesh;
    };
    const see = new THREE.MeshStandardMaterial({ transparent: true });
    const [frame, film, glass] = [named('Team Banner @2006', new THREE.MeshStandardMaterial()), named('Team Banner @2006.001', [see, see]), named('Glass @7', see)];
    const court = new THREE.Group();
    court.add(frame, film, glass, new THREE.Group());
    return { court, frame, film, glass };
  };
  const drawn = (mesh: THREE.Object3D) => mesh.layers.test(new THREE.Layers());

  it('reads the banners of a court\'s file, and none from a file without them or that does not say how one is drawn', () => {
    expect(readGameBanners(environment())?.placed.map(banner => banner.team)).toEqual([0, 1]);
    // A banner whose place is no place is left out; one of no team stays
    const some = readGameBanners({ ...environment(), teamBanners: [{ place: 1 }, { ...environment().teamBanners[0], team: null }] });
    expect(some?.placed.map(banner => banner.team)).toEqual([null]);

    for (const none of [null, {}, { ...environment(), teamBanners: undefined }, { ...environment(), teamBanners: [7] }, environment({ unitMeters: 0 }), environment({ panel: sprite({ size: [1] }) }),
      environment({ emblem: sprite({ levels: { black: 0 } }) }), environment({ teamColors: { 0: 'blue' } }), environment({ pictures: {} }), environment({ pictures: { ...environment().teamBanner.pictures, emblems: { uri } } })])
      expect(readGameBanners(none)).toBeNull();
  });

  it('gives each team its own emblem, and the ninth to no team or one with none', () => {
    const { emblems } = readGameBanners(environment())!.pictures;
    expect([0, 1, 5, 8, -1, null].map(team => emblemCell(emblems, team))).toEqual([[0, 0], [1, 0], [2, 1], [2, 2], [2, 2], [2, 2]]);
  });

  it('is as strong as the brightness says, and up to 1 more from afar, its white point too', () => {
    const { panel } = readGameBanners(environment())!;
    const [near, between, far] = [0.1, 1.3, 50].map(distance => spriteLight(panel, 0.5, distance));
    expect(near).toEqual({ intensity: 5, white: 0.3 });
    expect(between.intensity).toBeCloseTo(5.5, 6);
    expect(between.white).toBeCloseTo(0.6, 6);
    expect(far.intensity).toBe(6);
    expect(far.white).toBeCloseTo(0.9, 6);
  });

  it('hangs the film, the team\'s panel and its emblem at each banner, facing as it does, in place of the model\'s own film', () => {
    const { court, frame, film, glass } = courtOf();
    const textures: THREE.Texture[] = [];
    const made = gameBanners(THREE, readGameBanners(environment())!, court, () => textures[textures.push(new THREE.Texture()) - 1], () => 1);

    expect([frame, film, glass].map(drawn)).toEqual([true, false, true]);
    expect(made.group.children.map(banner => [banner.name, banner.children.map(part => part.name)])).toEqual([
      ['game-banner-2006', ['film', 'panel', 'emblem']], ['game-banner-2007', ['film', 'panel', 'emblem']]]);
    made.group.updateMatrixWorld(true);
    const [, panel, emblem] = made.group.children[1].children as THREE.Mesh<THREE.BufferGeometry, THREE.ShaderMaterial>[];
    // Its light goes the way the banner faces, and its right side is a viewer's right
    expect(new THREE.Vector3(0, 0, 1).transformDirection(panel.matrixWorld).z).toBeCloseTo(-1, 6);
    expect(new THREE.Vector3(1, 0, 0).transformDirection(panel.matrixWorld).x).toBeCloseTo(-1, 6);
    expect(panel.getWorldScale(new THREE.Vector3()).x).toBeCloseTo(0.2 * 1.03 * 3.048, 6);
    expect((emblem.material.uniforms['cell'].value as THREE.Vector4).toArray()).toEqual([1 / 3, 0, 1 / 3, 1 / 3]);
    // Its light, seen from far off: the team's color, and white; the points only where there are any
    const camera = new THREE.PerspectiveCamera();
    camera.updateMatrixWorld();
    for (const mesh of [panel, emblem]) mesh.onBeforeRender(null as never, null as never, camera, null as never, null as never, null as never);
    const light = (mesh: typeof panel) => (mesh.material.uniforms['tint'].value as THREE.Vector3).toArray();
    [0.99 * 6, 0.15 * 6, 0.15 * 6].forEach((c, i) => expect(light(panel)[i]).toBeCloseTo(c, 5));
    expect(light(emblem)).toEqual([6.5, 6.5, 6.5]);
    expect([panel, emblem].map(mesh => (mesh.material.uniforms['levels'].value as THREE.Vector4).w)).toEqual([1, 0]);
    expect([panel, emblem].map(mesh => mesh.material.uniforms['row'].value as number)).toEqual([0.4, 0]);
    expect(panel.material.fragmentShader).toBe(BANNER_FRAGMENT);

    const freed = textures.map(texture => spyOn(texture, 'dispose'));
    made.dispose();
    expect(freed).toHaveSize(4);
    freed.forEach(dispose => expect(dispose).toHaveBeenCalledTimes(1));
    expect(drawn(film)).withContext('the model\'s own again').toBeTrue();
  });

  it('gives a banner of a team without a color a white panel', () => {
    const banners = readGameBanners({ ...environment(), teamBanners: [{ ...environment().teamBanners[0], team: null }] })!;
    const made = gameBanners(THREE, banners, new THREE.Group(), () => new THREE.Texture());
    const panel = made.group.children[0].children[1] as THREE.Mesh<THREE.BufferGeometry, THREE.ShaderMaterial>;
    panel.onBeforeRender(null as never, null as never, new THREE.PerspectiveCamera(), null as never, null as never, null as never);
    const [r, g, b] = (panel.material.uniforms['tint'].value as THREE.Vector3).toArray();
    expect([g, b]).toEqual([r, r]);
    made.dispose();
  });
});
