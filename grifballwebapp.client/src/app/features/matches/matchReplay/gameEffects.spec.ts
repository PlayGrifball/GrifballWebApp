import * as THREE from 'three';
import { EFFECT_FRAGMENT, EffectSystem, effectVertex, fadeAt, GAME_GRAVITY, gameEffects, GameEffects, particlesOf, readGameEffects } from './gameEffects';

const flat = (value: number) => ({ min: value, max: value, of: 'random' as const, segments: [[1, 0, 0, 0, 0] as [number, number, number, number, number]] });

/** A steam-like system: one sprayer, 2 a second, each living 2 s, rising slowly with drag, pulled down. */
const steam = (): EffectSystem => ({
  color: 'secondary',
  emitters: [{ shape: 'sprayer', radius: flat(0), angle: 0, rate: 2 }],
  lifespan: flat(2), speed: flat(1), gravity: 0.2, drag: flat(0),
  size: flat(5), scale: { min: 0.2, max: 0.6, of: 'age', segments: [[1, 0, 0, 1, 0]] },
  intensity: 3, alpha: { min: 0, max: 1, of: 'age', segments: [[1, 0, 0, -1, 1]] }, alpha2: 0.5,
  tint: { a: [1, 1, 1], b: [0.5, 0.5, 0.5] },
  fades: { nearCutoff: 0, nearRange: 0, farRange: 15, farCutoff: 20 }, lodDropDistance: 20,
  picture: 'steam', frames: 15, frameIndex: 0, animationRate: 0.4, blend: 'alpha',
});

const environment = (system = steam()) => ({
  effects: { unitMeters: 3.048, gravity: 3.2174, systems: { steamFalling: system }, pictures: { steam: { uri: 'data:image/png;base64,AA==', columns: 4, rows: 4 } } },
  placedEffects: [{ effect: 'steamFalling', position: [10, 20, 30], up: [0, 1, 0], forward: [1, 0, 0], fxScale: 2, primary: [1, 1, 1], secondary: [0.4, 0.7, 0.8] }],
});

describe('readGameEffects', () => {
  it('reads the level\'s effects and the map\'s placed ones, leaving out a placed one with no system or picture', () => {
    const raw = environment();
    raw.placedEffects.push({ ...raw.placedEffects[0], effect: 'unknown' });

    const read = readGameEffects(raw)!;

    expect(read.placed.map(p => p.effect)).toEqual(['steamFalling']);
    expect([read.unitMeters, read.gravity]).toEqual([3.048, 3.2174]);
  });

  it('is null for a court with nothing to play, and takes the game\'s gravity when the file gives none', () => {
    expect(readGameEffects(undefined)).toBeNull();
    expect(readGameEffects({ ...environment(), placedEffects: [] })).toBeNull();
    expect(readGameEffects({ effects: { ...environment().effects, unitMeters: 0 }, placedEffects: environment().placedEffects })).toBeNull();
    const raw = environment();
    expect(readGameEffects({ ...raw, effects: { ...raw.effects, gravity: 'none' } })!.gravity).toBeCloseTo(GAME_GRAVITY, 6);
  });
});

describe('particlesOf', () => {
  const down: [number, number, number] = [-1, 0, 0];

  it('gives the particles born at the rate that are still alive, the same ones for the same moment', () => {
    const live = particlesOf(steam(), 10, 4.1667, down);

    // Born every 0.5 s, living 2 s: those of 8.5, 9, 9.5 and 10 s (8 s is just gone)
    expect(live.map(p => p.seconds)).toEqual([1.5, 1, 0.5, 0]);
    expect(live.map(p => p.age)).toEqual([0.75, 0.5, 0.25, 0]);
    expect(particlesOf(steam(), 10, 4.1667, down)).toEqual(live);
  });

  it('moves them up the effect at their speed, pulled down by half the multiplier of the gravity, slowed by drag', () => {
    const [still] = particlesOf(steam(), 1, 4.1667, down).filter(p => Math.abs(p.seconds - 1) < 1e-9);
    // 1 unit/s up for 1 s, minus 0.5 x 0.2 x 4.1667 x 1^2 / 2 down
    expect(still.at[0]).toBeCloseTo(1 - 0.5 * 0.2 * 4.1667 / 2, 6);

    const dragged = { ...steam(), drag: flat(2), gravity: 0 };
    const [slowed] = particlesOf(dragged, 1, 4.1667, down).filter(p => Math.abs(p.seconds - 1) < 1e-9);
    expect(slowed.at[0]).toBeCloseTo((1 - Math.exp(-2)) / 2, 6);
  });

  it('starts them in the effect\'s FX scale but moves them in the game\'s units', () => {
    const still = { ...steam(), gravity: 0, emitters: [{ shape: 'plane' as const, axis: [0, 1, 1] as [number, number, number], angle: 0, offset: [[0, 0, 2], [0, 0, 2]] as [[number, number, number], [number, number, number]], rate: 2 }] };
    const [one] = particlesOf(still, 1, GAME_GRAVITY, down, 1).filter(p => Math.abs(p.seconds - 1) < 1e-9);
    const [three] = particlesOf(still, 1, GAME_GRAVITY, down, 3).filter(p => Math.abs(p.seconds - 1) < 1e-9);
    // Offset 2 across, three times as far; the 1 unit up it moved, the same
    expect(three.at[2]).toBeCloseTo(one.at[2] * 3, 6);
    expect(three.at[0]).toBeCloseTo(one.at[0], 6);
  });

  it('starts a plane emitter\'s particles across its plane, between its offsets, and none from an emitter with no rate', () => {
    const plane: EffectSystem = { ...steam(), gravity: 0, speed: flat(0),
      emitters: [{ shape: 'plane', axis: [0, 0.4, 0.2], angle: 30, offset: [[0, 0, 1], [0, 0, 1.5]], rate: 4 }, { shape: 'sprayer', angle: 0, rate: 0 }] };

    const live = particlesOf(plane, 5, 4.1667, down);

    expect(live.length).toBeGreaterThan(0);
    expect(live.every(p => p.emitter === 0 && Math.abs(p.at[1]) <= 0.4 && p.at[2] >= 0.8 && p.at[2] <= 1.7)).toBeTrue();
  });
});

describe('fadeAt', () => {
  it('fades in from the near cutoff over its range and out to the far cutoff', () => {
    const fades = { nearCutoff: 1, nearRange: 2, farRange: 15, farCutoff: 20 };
    expect([fadeAt(fades, 0.5), fadeAt(fades, 2), fadeAt(fades, 10), fadeAt(fades, 17.5), fadeAt(fades, 25)]).toEqual([0, 0.5, 1, 0.5, 0]);
    expect(fadeAt({ nearCutoff: 0, nearRange: 0, farRange: 5, farCutoff: 5 }, 100)).toBe(1);
  });
});

describe('gameEffects', () => {
  const camera = (at: [number, number, number]) => {
    const c = new THREE.PerspectiveCamera();
    c.position.set(...at);
    c.updateMatrixWorld(true);
    return c;
  };

  it('draws each placed effect\'s live particles as instances, tinted in its color, until the camera is beyond its reach', () => {
    const loaded: string[] = [];
    const effects = gameEffects(THREE, readGameEffects(environment()) as GameEffects, url => { loaded.push(url); return new THREE.Texture(); }, () => 10, 2);
    const mesh = effects.group.children[0] as THREE.Mesh<THREE.InstancedBufferGeometry, THREE.ShaderMaterial>;

    expect(effects.group.name).toBe('game-effects');
    expect(loaded).toEqual(['data:image/png;base64,AA==']);
    expect((mesh.material.uniforms['atlas'].value as THREE.Texture).flipY).toBeFalse();
    mesh.onBeforeRender(null as never, null as never, camera([10, 20, 40]), null as never, null as never, null as never);
    // The newest particle (age 0) is fully there; the 1.5 s old one fades (alpha 1 - age)
    expect(mesh.geometry.instanceCount).toBe(4);
    const tint = mesh.geometry.getAttribute('tint');
    // The secondary color x intensity 3 x exposure 2 x the tint's first end (age 0 particle's own random may vary it)
    expect(tint.getX(0)).toBeGreaterThan(0);
    expect(tint.getW(3)).toBeCloseTo(0.5, 6);

    // Far beyond 20 units x 3.048 m: dropped
    mesh.onBeforeRender(null as never, null as never, camera([10, 20, 1000]), null as never, null as never, null as never);
    expect(mesh.geometry.instanceCount).toBe(0);
    effects.dispose();
  });

  it('takes the camera\'s distance where the scene has moved the court to, its floor down to the ground', () => {
    const effects = gameEffects(THREE, readGameEffects(environment()) as GameEffects, () => new THREE.Texture(), () => 10);
    const court = new THREE.Group();
    court.position.y = -152.4;
    court.add(effects.group);
    court.updateMatrixWorld(true);
    const mesh = effects.group.children[0] as THREE.Mesh<THREE.InstancedBufferGeometry, THREE.ShaderMaterial>;

    mesh.onBeforeRender(null as never, null as never, camera([10, 20 - 152.4, 40]), null as never, null as never, null as never);

    expect(mesh.geometry.instanceCount).toBe(4);
    effects.dispose();
  });

  it('drops and fades an effect by the game\'s units, whatever its FX scale', () => {
    const effects = gameEffects(THREE, readGameEffects(environment()) as GameEffects, () => new THREE.Texture(), () => 10);
    const mesh = effects.group.children[0] as THREE.Mesh<THREE.InstancedBufferGeometry, THREE.ShaderMaterial>;
    const from = (units: number) => mesh.onBeforeRender(null as never, null as never, camera([10, 20, 30 + units * 3.048]), null as never, null as never, null as never);

    // 25 units away: beyond the 20 it drops at, though within 20 x its FX scale of 2
    from(25);
    expect(mesh.geometry.instanceCount).toBe(0);

    // 17.5 units from the newest particle (still at the effect's marker): half way through its fade from 15 to 20
    from(17.5);
    expect(mesh.geometry.instanceCount).toBe(4);
    expect(mesh.geometry.getAttribute('tint').getW(3)).toBeCloseTo(0.5 * 0.5, 4);
    effects.dispose();
  });

  it('stands in the scene\'s fog: what covers the scene takes the fog\'s own light too, light added to it is only dimmed', () => {
    const fog = { gameFogSun: { value: new THREE.Vector3(0, 1, 0) } };
    const materialOf = (blend: 'alpha' | 'additive', through: typeof fog | null) => {
      const effects = gameEffects(THREE, readGameEffects(environment({ ...steam(), blend })) as GameEffects, () => new THREE.Texture(), () => 10, 0.5, through);
      return (effects.group.children[0] as THREE.Mesh<THREE.InstancedBufferGeometry, THREE.ShaderMaterial>).material;
    };

    const steamy = materialOf('alpha', fog), spray = materialOf('additive', fog), clear = materialOf('alpha', null);

    expect(steamy.uniforms['gameFogSun']).toBe(fog.gameFogSun);
    expect([steamy.vertexShader, clear.vertexShader]).toEqual([effectVertex(true), effectVertex(false)]);
    expect([steamy, spray].map(m => m.uniforms['hazed'].value)).withContext('at the camera\'s exposure, or none').toEqual([0.5, 0]);
    expect(EFFECT_FRAGMENT).toContain('* vGameFogThrough + vGameFog * hazed');
  });

  it('is put in the see-through order by where its object stands, not by its mesh at the court\'s middle', () => {
    const effects = gameEffects(THREE, readGameEffects(environment()) as GameEffects, () => new THREE.Texture());

    expect(effects.group.children[0].userData['sortPlace']).toEqual([10, 20, 30]);
    effects.dispose();
  });

  it('adds an additive system\'s light, and stands an effect without a forward or with one along its up', () => {
    const raw = environment({ ...steam(), blend: 'additive' });
    raw.placedEffects[0] = { ...raw.placedEffects[0], forward: null as never };
    raw.placedEffects.push({ ...raw.placedEffects[0], forward: [0, 1, 0] });

    const effects = gameEffects(THREE, readGameEffects(raw) as GameEffects, () => new THREE.Texture());

    const materials = effects.group.children.map(c => (c as THREE.Mesh<THREE.BufferGeometry, THREE.ShaderMaterial>).material);
    expect(materials.map(m => [m.blending, m.blendDst])).toEqual([[THREE.CustomBlending, THREE.OneFactor], [THREE.CustomBlending, THREE.OneFactor]]);
    effects.dispose();
  });
});
