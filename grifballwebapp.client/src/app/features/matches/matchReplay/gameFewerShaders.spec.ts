import * as THREE from 'three';
import { plainLook, sameLooks, WHITE_FOR } from './gameFewerShaders';

describe('gameFewerShaders', () => {
  const picture = () => new THREE.Texture();
  const court = (...materials: THREE.Material[]) => {
    const root = new THREE.Group();
    for (const material of materials) root.add(new THREE.Mesh(new THREE.BufferGeometry(), material));
    return root;
  };

  it('gives every plain look the same pictures, white where it had none, so that one shader draws them all', () => {
    const own = picture(), colored = new THREE.MeshStandardMaterial({ map: own, color: 0x112233 }), glowing = new THREE.MeshStandardMaterial({ emissiveMap: own, emissive: 0xffffff }), bare = new THREE.MeshStandardMaterial();

    const white = sameLooks(THREE, court(colored, glowing, bare))!;

    expect([...(white.image as unknown as { data: Uint8Array }).data]).toEqual([255, 255, 255, 255]);
    for (const name of WHITE_FOR) expect([colored[name], glowing[name], bare[name]].every(Boolean)).withContext(name).toBeTrue();
    // Its own pictures and numbers stay
    expect([colored.map, glowing.emissiveMap]).toEqual([own, own]);
    expect(colored.color.getHex()).toBe(0x112233);
    expect(bare.map).toBe(white);
    // The shader is worked out again
    expect(bare.version).toBeGreaterThan(0);
  });

  it('leaves alone what has a shader of its own, what is left out, and a look that has them all', () => {
    const coated = new THREE.MeshStandardMaterial(), rock = new THREE.MeshStandardMaterial(), lake = new THREE.MeshStandardMaterial();
    coated.userData['coated'] = true;
    rock.defines = { ...rock.defines, ROCK_LAYERS: 1 };
    const others = [coated, rock, new THREE.MeshStandardMaterial({ alphaTest: 0.5 }), new THREE.MeshStandardMaterial({ normalMap: picture() }), new THREE.MeshBasicMaterial()];
    const whole = new THREE.MeshStandardMaterial(Object.fromEntries(WHITE_FOR.map(name => [name, picture()])));

    expect(others.some(plainLook)).toBeFalse();
    expect(sameLooks(THREE, court(...others, lake, whole), material => material === lake)).toBeNull();
    expect(lake.map).toBeNull();
    expect(whole.version).toBe(0);
  });
});
