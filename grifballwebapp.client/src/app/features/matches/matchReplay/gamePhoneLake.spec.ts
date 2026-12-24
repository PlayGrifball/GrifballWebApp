import * as THREE from 'three';
import { isLake, LAKE_LOOK, phoneLakes } from './gamePhoneLake';

describe('gamePhoneLake', () => {
  /** A flat sheet as the court's file has the lake, changed as `with` says. */
  const sheet = ({ meters = 600, ...changed }: THREE.MeshStandardMaterialParameters & { meters?: number } = {}) => {
    const geometry = new THREE.PlaneGeometry(meters, meters).rotateX(-Math.PI / 2);
    return new THREE.Mesh<THREE.BufferGeometry, THREE.MeshStandardMaterial>(geometry, new THREE.MeshStandardMaterial({ roughness: 0.04, metalness: 0, normalMap: new THREE.Texture(), ...changed }));
  };

  it('knows a lake: a wide, flat, smooth sheet with waves; not a pane, a painted floor, metal, a cliff or a small plate', () => {
    expect(isLake(THREE, sheet())).toBeTrue();
    const several = new THREE.Mesh(sheet().geometry, [sheet().material]), cliff = sheet();
    cliff.rotation.x = 1;
    cliff.updateMatrixWorld();
    for (const other of [sheet({ transparent: true }), sheet({ map: new THREE.Texture() }), sheet({ metalness: 1 }), sheet({ roughness: 0.5 }), sheet({ normalMap: null }), sheet({ meters: 90 }), several, cliff, new THREE.Group(),
      new THREE.Mesh(sheet().geometry, new THREE.MeshBasicMaterial())]) expect(isLake(THREE, other)).toBeFalse();
  });

  it('draws the lake with the game\'s color, a softer mirror and lower waves, and leaves the rest of the court', () => {
    const lake = sheet(), floor = sheet({ meters: 90 });

    expect(phoneLakes(THREE, new THREE.Group().add(lake, floor))).toBe(1);

    const { material } = lake;
    expect([material.transparent, material.opacity]).withContext('its bed shows through').toEqual([true, LAKE_LOOK.opacity]);
    expect(lake.renderOrder).withContext('drawn before the panes in front of it').toBeLessThan(0);
    expect([material.roughness, material.normalScale.x, material.color.g]).toEqual([LAKE_LOOK.roughness, LAKE_LOOK.waves, LAKE_LOOK.color[1]]);
    const shader = { uniforms: {}, vertexShader: THREE.ShaderLib.standard.vertexShader, fragmentShader: THREE.ShaderLib.standard.fragmentShader };
    material.onBeforeCompile(shader as never, null as never);
    expect(shader.fragmentShader).toContain(`indirectSpecular *= ${LAKE_LOOK.mirrored.toFixed(2)}`);
    expect(material.customProgramCacheKey()).toContain('phone-lake');
    expect(floor.material.roughness).toBeCloseTo(0.04, 9);
  });
});
