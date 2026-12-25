import * as THREE from 'three';
import { asItWas } from './asItWas';

describe('asItWas', () => {
  /** A plain court with a player on it, and what a new court makes of them. */
  const stage = () => {
    const scene = new THREE.Scene(), plain = new THREE.Group(), white = new THREE.HemisphereLight(0xffffff, 0x222222, 2), shadows = { enabled: false, type: 0 };
    const room = scene.environment = new THREE.Texture(), arms = new THREE.Scene();
    const player = new THREE.Mesh(new THREE.BufferGeometry(), new THREE.MeshStandardMaterial()), own = () => 'own';
    const coated = new THREE.Mesh(new THREE.BufferGeometry(), [new THREE.MeshStandardMaterial()]), [coat] = coated.material;
    coat.defines = { COAT: 1 };
    coat.customProgramCacheKey = own;
    const hand = new THREE.Mesh(new THREE.BufferGeometry(), new THREE.MeshStandardMaterial());
    arms.add(hand);
    scene.add(plain, white, player, coated);
    const court = new THREE.Group(), hidden = new THREE.Group(), theirs = () => 'theirs';
    const come = () => {
      hidden.visible = plain.visible = false;
      scene.add(court, hidden);
      Object.assign(scene, { background: new THREE.Color(1, 0, 0), environment: new THREE.Texture(), environmentIntensity: 0.5 });
      white.intensity = 0;
      white.color.set(0xff0000);
      Object.assign(shadows, { enabled: true, type: 1 });
      for (const material of [player.material, coat, hand.material]) {
        material.customProgramCacheKey = theirs;
        material.defines = { ...material.defines, FOG: 1 };
      }
    };
    const state = () => ({
      court: court.visible, hidden: hidden.visible, plain: plain.visible, white: white.intensity, color: white.color.getHex(), shadows: { ...shadows },
      background: scene.background, environment: scene.environment, intensity: scene.environmentIntensity,
      joined: [player.material, coat, hand.material].map(material => [Object.hasOwn(material, 'customProgramCacheKey') ? material.customProgramCacheKey() : null, Object.keys(material.defines ?? {})]),
    });
    return { scene, plain, white, shadows, arms, room, come, state };
  };

  it('does a thing with the scene as it was, and puts the new court back after', () => {
    const { scene, plain, white, shadows, arms, room, come, state } = stage(), before = asItWas(scene, white, plain, shadows, [arms]), was = state().joined;
    come();
    const now = state();
    let then: ReturnType<typeof state> | undefined;

    before.once(() => { then = state(); });

    expect(then).toEqual({
      court: false, hidden: false, plain: true, white: 2, color: 0xffffff, shadows: { enabled: false, type: 0 },
      background: null, environment: room, intensity: 1, joined: was,
    });
    expect(was.map(([key]) => key)).toEqual([null, 'own', null]);
    expect(state()).toEqual(now);
    expect(now.joined.map(([key]) => key)).toEqual(['theirs', 'theirs', 'theirs']);
  });

  it('gives what stays its own shaders back for good, to be drawn with at once', () => {
    const { scene, plain, white, shadows, arms, come, state } = stage(), before = asItWas(scene, white, plain, shadows, [arms]), was = state().joined;
    const materials = [...scene.children, ...arms.children].flatMap(part => ((part as THREE.Mesh).material ?? []) as THREE.Material[]);
    come();
    const versions = materials.map(({ version }) => version);

    before.forGood();

    expect(state().joined).toEqual(was);
    expect(materials.map(({ version }, i) => version > versions[i])).toEqual([true, true, true]);
    // The court itself is the caller's to take away
    expect(state().background).not.toBeNull();
  });

  it('puts the new court back when the thing fails, and does without shadows to set', () => {
    const { scene, plain, white, come, state } = stage(), before = asItWas(scene, white, plain);
    come();
    const now = state();

    expect(() => { before.once(() => { throw new Error('lost'); }); }).toThrowError('lost');

    expect(state()).toEqual(now);
  });
});
