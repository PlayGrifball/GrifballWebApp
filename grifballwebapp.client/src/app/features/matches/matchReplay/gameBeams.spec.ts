import { BEAM_FOG, CAMERA_FADE, cameraFade, columnStreaks, effectTime, emitterUp, GameBeams, gameBeams, gameFunction, GameFunction, GameSystem, hash, mostOf, NO_FADES, NO_BEAM_FOG, quadVertex, readGameBeams, spritesAlive, spriteVertex } from './gameBeams';

describe('gameBeams', () => {
  const loop = { main: 4, delay: 4 };
  const constant = (value: number): GameFunction => ({ min: value, max: value, of: 'age', segments: [[1, 0, 0, 0, 0]] });
  const ranged = (lo: number, hi: number): GameFunction => ({ min: lo, max: hi, of: 'random', segments: [[1, 0, 0, 1, 0]] });

  it('evaluates the game\'s functions: the first segment reaching x, its cubic, the clamp and the range', () => {
    // Two segments: 2x up to 0.5, then 1 (clamped); range 10..20
    const f: GameFunction = { min: 10, max: 20, of: 'age', clamp: true, segments: [[0.5, 0, 0, 2, 0], [1, 0, 0, 0, 1]] };
    expect(gameFunction(f, { age: 0.25, system: 0, random: 0 })).toBeCloseTo(15, 9);
    expect(gameFunction(f, { age: 0.75, system: 0, random: 0 })).toBeCloseTo(20, 9);
    // Its input is saturated, and the cubic's terms are c3 x^3 + c2 x^2 + c1 x + c0
    expect(gameFunction({ min: 0, max: 1, of: 'system', segments: [[1, 1, 0, 0, 0]] }, { age: 0, system: 2, random: 0 })).toBe(1);
    expect(gameFunction({ min: 0, max: 1, of: 'system', segments: [[1, 1, 1, 1, 1]] }, { age: 0, system: 0.5, random: 0 })).toBeCloseTo(1.875, 9);
    // A ranged one is lerp(fB(x), fA(x), the particle's random number)
    const r: GameFunction = { min: 0, max: 1, of: 'age', ranged: true, fA: [[1, 0, 0, 0, 1]], fB: [[1, 0, 0, 0, 0]] };
    expect(gameFunction(r, { age: 0.3, system: 0, random: 0.25 })).toBeCloseTo(0.25, 9);
    expect(gameFunction(ranged(2, 4), { age: 0, system: 0, random: 0.5 })).toBe(3);
  });

  it('plays "main" then "delay": the system age is the event\'s age over its duration, 1 once it is over', () => {
    expect(effectTime(1, loop)).toEqual({ cycle: 0, at: 1, main: true, system: 0.25 });
    expect(effectTime(5, loop)).toEqual({ cycle: 0, at: 5, main: false, system: 1 });
    // The next loop: 1 s into its "main"
    expect(effectTime(9, loop).system).toBe(0.25);
    expect(effectTime(-1, loop)).toEqual({ cycle: -1, at: 7, main: false, system: 1 });
  });

  const column: GameSystem = {
    name: 'column', space: 'world', path: [2.5, 82.5], drag: 0.2,
    emitters: [{ color: 'override1', rate: constant(10) }],
    speed: ranged(-4, -2), lifespan: ranged(1, 2), size: constant(1), intensity: constant(100), alpha: constant(1), pixel: {},
  };

  it('drops the column\'s streaks at its rate during "main", falling back down the axis, none outliving its lifespan', () => {
    const streaks = columnStreaks(column, 3, loop);

    // 10 a second, living 1 to 2 s: about 15 alive 3 s in
    expect(streaks.length).toBeGreaterThan(8);
    expect(streaks.length).toBeLessThan(22);
    for (const s of streaks) {
      expect(s.age).toBeGreaterThanOrEqual(0);
      expect(s.age).toBeLessThan(1);
      // Born between the path's start and where the emitter is now, then fallen (never above the emitter)
      expect(s.up).toBeLessThanOrEqual(emitterUp(column, 0.75) + 1e-9);
    }
    // The same moment, the same streaks; none in a quiet "delay" once the last have died
    expect(columnStreaks(column, 3, loop)).toEqual(streaks);
    expect(columnStreaks(column, 7.5, loop)).toEqual([]);
  });

  it('draws the same random numbers for the same particle', () => {
    expect(hash(1, 2, 3)).toBe(hash(1, 2, 3));
    expect(hash(1, 2, 3)).not.toBe(hash(1, 2, 4));
    expect(hash(5)).toBeGreaterThanOrEqual(0);
    expect(hash(5)).toBeLessThan(1);
  });

  const picture = 'data:image/png;base64,iVBORw0KGgo=';
  const environment = {
    beacons: [{ position: [1, 2, 3], up: [0, 1, 0] }, { position: [1, 2], up: [0, 1, 0] }],
    beam: {
      unitMeters: 3.048, rise: 80, loop, colors: { override1: [0.4, 0.7, 0.8] },
      pictures: { streak: picture, distortion: picture, ballBase: picture, ballAlpha: picture },
      systems: [
        column,
        { name: 'ball', space: 'local', path: [0, 80], emitters: [{ color: 'override1', count: 1 }], lifespan: constant(2), size: constant(7.5),
          model: 'sphere', intensity: constant(150), alpha: constant(1), pixel: { base: 'ballBase', alpha: 'ballAlpha', distortion: 'distortion', exposed: true } },
      ],
    },
  };

  it('reads the level\'s effect and the map\'s beacons (dropping any without a place), and has none without them', () => {
    const beams = readGameBeams(environment)!;
    expect(beams.beacons).toEqual([{ position: [1, 2, 3], up: [0, 1, 0] }]);
    expect([beams.unitMeters, beams.rise, beams.loop]).toEqual([3.048, 80, loop]);
    expect(beams.systems.map(s => s.name)).toEqual(['column', 'ball']);

    expect(readGameBeams({ ...environment, beacons: [] })).toBeNull();
    expect(readGameBeams({ beacons: environment.beacons })).toBeNull();
    expect(readGameBeams({ ...environment, beam: { ...environment.beam, loop: {} } })).toBeNull();
    expect(readGameBeams(null)).toBeNull();
  });

  it('builds a column and a ball a beacon, plays them by the clock (the ball while it lives), and lets go of all it made', async () => {
    const THREE = await import('three');
    let now = 1;
    const loaded: InstanceType<typeof THREE.Texture>[] = [];
    const beams = gameBeams(THREE, readGameBeams(environment) as GameBeams, () => { const t = new THREE.Texture(); loaded.push(t); return t; }, () => now, 8);

    const column = beams.group.getObjectByName('game-beam-column') as InstanceType<typeof THREE.Mesh>;
    const ball = beams.group.getObjectByName('game-beam-ball') as InstanceType<typeof THREE.Mesh>;
    expect(column).toBeDefined();
    // 1 s into "main": the ball is a quarter of the way up (20 units of 3.048 m) and lit at 150 times the exposure
    expect(ball.visible).toBeTrue();
    expect(ball.position.y).toBeCloseTo(2 + 20 * 3.048, 6);
    expect((ball.material as InstanceType<typeof THREE.ShaderMaterial>).uniforms['intensity'].value).toBe(150 * 8);
    expect((column.geometry as InstanceType<typeof THREE.InstancedBufferGeometry>).instanceCount).toBeGreaterThan(0);

    // Past its 2 s life the ball is gone until the next "main"
    now = 3;
    column.onBeforeRender(null as never, null as never, null as never, null as never, null as never, null as never);
    expect(ball.visible).toBeFalse();

    const freed = jasmine.createSpy('dispose');
    for (const texture of loaded) texture.addEventListener('dispose', freed);
    beams.dispose();
    expect(freed).toHaveBeenCalledTimes(loaded.length);
  });

  it('takes a function\'s last segment past its end, and its minimum without segments', () => {
    const short: GameFunction = { min: 0, max: 10, of: 'age', segments: [[0.5, 0, 0, 0, 0.5]] };
    expect(gameFunction(short, { age: 0.8, system: 0, random: 0 })).toBe(5);
    expect(gameFunction({ min: 3, max: 9, of: 'age' }, { age: 0.5, system: 0, random: 0 })).toBe(3);
  });

  it('drops no streaks for an emitter without a rate, and leaves them where they were born without a speed or drag', () => {
    const still: GameSystem = { ...column, speed: undefined, drag: undefined, emitters: [{ color: 'override1' }, { color: 'override1', rate: constant(10) }] };

    const streaks = columnStreaks(still, 2, loop);

    expect(streaks.length).toBeGreaterThan(0);
    expect(streaks.every(s => s.emitter === 1)).toBeTrue();
    // Born on the path at their emitter's place when they were spawned, not fallen since
    expect(streaks.every(s => s.up >= 2.5 && s.up <= emitterUp(still, 0.5) + 1e-9)).toBeTrue();
  });

  it('plays every kind of system it is given: stretched, scrolling, unexposed, in an unknown color, by the page\'s clock', async () => {
    const THREE = await import('three');
    const shaped: GameSystem = {
      ...column, emitters: [{ color: 'nowhere', rate: constant(10) }],
      scaleX: constant(0.5), alpha2: constant(0.5),
      scaleY: { min: 1, max: 2, of: 'age', ranged: true, fA: [[1, 0, 0, 0, 1]], fB: [[1, 0, 0, 0, 0]] },
      pixel: { distortionScale: [0.5, 1], distortionSlide: [-0.5, 0.5], distortionStrength: 0.1 },
    };
    const sphere = (name: string, extra: Partial<GameSystem>): GameSystem => ({
      name, space: 'local', path: [0, 80], emitters: [], lifespan: constant(4), size: constant(16), model: 'sphere',
      intensity: constant(2), alpha: constant(0.2), pixel: { base: 'ballBase' }, ...extra,
    });
    const beams = readGameBeams({
      ...environment,
      beam: {
        ...environment.beam,
        systems: [shaped, sphere('ballLayer', { pixel: { base: 'ballBase', scrollV: 'base', exposed: true } }), sphere('haze', { scaleX: constant(2) })],
      },
    }) as GameBeams;
    spyOn(performance, 'now').and.returnValue(1000);

    const built = gameBeams(THREE, beams, () => new THREE.Texture());

    const layer = built.group.getObjectByName('game-beam-ballLayer') as InstanceType<typeof THREE.Mesh>;
    const haze = built.group.getObjectByName('game-beam-haze') as InstanceType<typeof THREE.Mesh>;
    // 1000 ms: 1 s into "main"
    expect((layer.material as InstanceType<typeof THREE.ShaderMaterial>).uniforms['scrollBase'].value).toBe(1);
    expect((layer.material as InstanceType<typeof THREE.ShaderMaterial>).uniforms['intensity'].value).toBe(2);
    expect(haze.scale.y).toBeCloseTo(haze.scale.x * 2, 9);
    expect((haze.material as InstanceType<typeof THREE.ShaderMaterial>).uniforms['color'].value.getHex()).toBe(new THREE.Color(0.4, 0.7, 0.8).getHex());
    const column3 = built.group.getObjectByName('game-beam-column') as InstanceType<typeof THREE.Mesh>;
    expect((column3.geometry as InstanceType<typeof THREE.InstancedBufferGeometry>).instanceCount).toBeGreaterThan(0);
    built.dispose();
  });

  const glow: GameSystem = {
    name: 'glow11', space: 'local', path: [0, 80], billboard: 'camera', emitters: [{ color: 'override1', count: 1 }],
    lifespan: constant(4), size: constant(6), intensity: constant(1), alpha: constant(1), rotation: 0.25, pixel: { base: 'glow11' },
  };
  const sparks: GameSystem = {
    name: 'sparks', space: 'world', path: [0, 80], billboard: 'camera', emitters: [{ color: 'override2', perUnit: 12 }],
    speed: ranged(0.25, 0.5), spray: { radius: 0.34, angle: 90 }, lifespan: ranged(1, 1.5), size: ranged(0.02, 0.05),
    intensity: constant(15), alpha: constant(1), rotation: ranged(0, 0.1), pixel: { base: 'spark', red: true },
  };

  it('rides a glow on the head for the 4 s of "main", and sheds the sparks along the path as the head passes', () => {
    const [riding] = spritesAlive(glow, 1, loop);
    expect([riding.up, riding.age, riding.across]).toEqual([20, 0.25, [0, 0]]);
    expect(spritesAlive(glow, 5, loop)).toEqual([]);

    // 1 s in, the head is 20 units up: 12 a unit shed below it, those older than their 1..1.5 s gone
    const shed = spritesAlive(sparks, 1, loop);
    expect(shed.length).toBeGreaterThan(0);
    expect(shed.every(p => p.up <= 20 + 0.5 && p.seconds <= 1.5 && Math.hypot(...p.across) <= 0.34 + 0.5)).toBeTrue();
    // None from an emitter with neither a count nor a rate per unit, nor from a path of no length
    expect(spritesAlive({ ...sparks, emitters: [{ color: 'override2' }] }, 1, loop)).toEqual([]);
    expect(spritesAlive({ ...sparks, path: [5, 5] }, 1, loop)).toEqual([]);
  });

  it('has every spark that lives and no other, though it looks at the young ones alone', () => {
    const { perUnit } = sparks.emitters[0], total = Math.floor(Math.abs(sparks.path[1] - sparks.path[0]) * perUnit!), counts = [0.4, 1, 3.9, 4.6, 5.4, 9].map(seconds => {
      const now = effectTime(seconds, loop), living: number[] = [];
      for (const cycle of [now.cycle - 1, now.cycle]) for (let n = 0; n < total; n++) {
        const alive = seconds - (cycle * 8 + (n / total) * loop.main);
        if (alive >= 0 && alive < gameFunction(sparks.lifespan, { age: 0, system: 0, random: hash(cycle, 0, n, 1) })) living.push(hash(cycle, 0, n));
      }
      expect(spritesAlive(sparks, seconds, loop).map(({ random }) => random)).withContext(String(seconds)).toEqual(living);
      return living.length;
    });
    expect(Math.max(...counts)).toBeGreaterThan(0);
  });

  it('knows the most a property comes to, either way', () => {
    expect(mostOf(ranged(-4, -2), 1)).toBe(4);
    expect(mostOf(constant(3), 1)).toBe(3);
    expect(mostOf(undefined, 7)).toBe(7);
    // A ranged one at both ends of its range
    expect(mostOf({ min: 0, max: 1, of: 'age', ranged: true, fA: [[1, 0, 0, 0, 5]], fB: [[1, 0, 0, 0, 1]] }, 1)).toBe(5);
  });

  it('draws a beacon and works it out only while the ball round all it shows is in the view, each by itself', async () => {
    const THREE = await import('three');
    const settings = { ...readGameBeams(environment) as GameBeams, beacons: [{ position: [0, 0, 0], up: [0, 1, 0] }, { position: [5000, 0, 0], up: [0, 1, 0] }], systems: [column, glow, sparks] } as GameBeams;
    let now = 1;
    const { group, dispose } = gameBeams(THREE, settings, () => new THREE.Texture(), () => now);
    group.position.y = -10;
    group.updateMatrixWorld(true);
    const frustumOf = (x: number, towards: number) => {
      const camera = new THREE.PerspectiveCamera(60, 1, 0.1, 2000);
      camera.position.set(x, 0, 600);
      camera.lookAt(x, 0, towards);
      camera.updateMatrixWorld();
      return new THREE.Frustum().setFromProjectionMatrix(camera.projectionMatrix.clone().multiply(camera.matrixWorldInverse));
    };
    const seen = (frustum: InstanceType<typeof THREE.Frustum>) => group.children.map(piece => piece.frustumCulled && piece.intersectsFrustum(frustum));

    expect(seen(frustumOf(0, 0))).toEqual([true, true, true, false, false, false]);
    expect(seen(frustumOf(5000, 0))).toEqual([false, false, false, true, true, true]);
    expect(seen(frustumOf(0, 1200)).some(Boolean)).toBeFalse();
    // Drawing the first beacon leaves the other as it was
    const centers = group.children.map(piece => ((piece as InstanceType<typeof THREE.Mesh>).geometry.getAttribute('center') as InstanceType<typeof THREE.BufferAttribute>)), before = centers.map(({ version }) => version);
    now = 1.5;
    group.children[0].onBeforeRender(null as never, null as never, null as never, null as never, null as never, null as never);
    expect(centers.map(({ version }, i) => version - before[i])).toEqual([1, 1, 1, 0, 0, 0]);
    dispose();
  });

  it('keeps every particle inside that ball, all through the effect', async () => {
    const THREE = await import('three');
    let now = 0;
    const { group, dispose } = gameBeams(THREE, { ...readGameBeams(environment) as GameBeams, systems: [column, glow, sparks] }, () => new THREE.Texture(), () => now), round: InstanceType<typeof THREE.Sphere>[] = [];
    group.updateMatrixWorld(true);
    group.children[0].intersectsFrustum({ intersectsSphere: (sphere: InstanceType<typeof THREE.Sphere>) => { round.push(sphere.clone()); return true; } } as never);
    const at = new THREE.Vector3(), ball = round[0];
    for (now = 0; now < 8; now += 0.25) {
      group.children[0].onBeforeRender(null as never, null as never, null as never, null as never, null as never, null as never);
      for (const piece of group.children) {
        const { geometry } = piece as InstanceType<typeof THREE.Mesh>, center = geometry.getAttribute('center'), size = geometry.getAttribute('shape');
        for (let i = 0; i < (geometry as InstanceType<typeof THREE.InstancedBufferGeometry>).instanceCount; i++)
          expect(at.set(center.getX(i), center.getY(i), center.getZ(i)).distanceTo(ball.center) + Math.hypot(size.getX(i), size.getY(i))).toBeLessThanOrEqual(ball.radius);
      }
    }
    dispose();
  });

  it('draws the sprite systems facing the camera, or across the up for the marker\'s, through their pictures', async () => {
    const THREE = await import('three');
    const flash: GameSystem = { ...glow, name: 'flash', path: [0, 0], billboard: 'marker', lifespan: constant(1), rotation: ranged(0, 1), pixel: { base: 'spark', red: true } };
    const beams = gameBeams(THREE, { ...readGameBeams(environment) as GameBeams, systems: [glow, sparks, flash] }, () => new THREE.Texture(), () => 0.5);

    const meshes = ['glow11', 'sparks', 'flash'].map(name => beams.group.getObjectByName(`game-beam-${name}`) as InstanceType<typeof THREE.Mesh>);
    const materials = meshes.map(m => m.material as InstanceType<typeof THREE.ShaderMaterial>);
    expect(materials.map(m => [m.uniforms['lying'].value, m.uniforms['redOnly'].value])).toEqual([[0, 0], [0, 1], [1, 1]]);
    // No uniform is named by a word GLSL ES 3.00 keeps for itself (`flat`: the shader would not compile, the system not be drawn)
    expect(materials.map(m => /uniform \w+ (flat|smooth|centroid|sample|patch|input|output|filter|active|common|half|fixed)\b/.test(m.vertexShader + m.fragmentShader))).toEqual([false, false, false]);
    expect(meshes.map(m => (m.geometry as InstanceType<typeof THREE.InstancedBufferGeometry>).instanceCount)).toEqual([1, jasmine.any(Number), 1]);
    expect((meshes[1].geometry as InstanceType<typeof THREE.InstancedBufferGeometry>).instanceCount).toBeGreaterThan(0);
    beams.dispose();
  });

  it('draws a sprite system that names no picture through the spark\'s', async () => {
    const THREE = await import('three');
    const read = readGameBeams(environment) as GameBeams;
    const asked: string[] = [];
    const beams = gameBeams(THREE, { ...read, pictures: { ...read.pictures, spark: 'spark.png' }, systems: [{ ...glow, name: 'bare', pixel: {} }] },
      url => { asked.push(url); return new THREE.Texture(); }, () => 0.5);
    expect(asked).toEqual(['spark.png']);
    const material = (beams.group.getObjectByName('game-beam-bare') as InstanceType<typeof THREE.Mesh>).material as InstanceType<typeof THREE.ShaderMaterial>;
    expect(material.uniforms['redOnly'].value).toBe(0);
    beams.dispose();
  });

  it('fades a particle by its depth from the camera as the game\'s vertex shader does: in over the near range, out over the far range up to the cutoff', () => {
    // The glows and the ball (far range 140, cutoff 160): from the court, 93 to 102 units deep, under half their light
    const glows = { nearCutoff: 0.5, nearRange: 1, farRange: 140, farCutoff: 160 };
    expect(cameraFade(glows, 102)).toBeCloseTo(58 / 140, 9);
    expect(cameraFade(glows, 20)).toBe(1);
    expect(cameraFade(glows, 160)).toBe(0);
    expect(cameraFade(glows, 1)).toBeCloseTo(0.5, 9);
    expect(cameraFade(glows, 0.5)).toBe(0);
    // The base flash (far range 80, cutoff 100) is gone from 100 units
    const flash = { nearCutoff: 0.5, nearRange: 1, farRange: 80, farCutoff: 100 };
    expect(cameraFade(flash, 102)).toBe(0);
    expect(cameraFade(flash, 60)).toBeCloseTo(0.5, 9);
    // The column and the sparks have the game's "none": whole at any depth the court sees
    expect(cameraFade(NO_FADES, 0.001)).toBe(1);
    expect(cameraFade(NO_FADES, 300)).toBe(1);
    // The shaders hold the same two ramps, and the effect's last level of detail
    expect(CAMERA_FADE).toContain('clamp((depth - fades.x) / fades.y, 0.0, 1.0) * clamp((fades.w - depth) / fades.z, 0.0, 1.0)');
    // The effect's place is in the court file's axes: it goes through the model's matrix before the camera's distance
    expect(CAMERA_FADE).toContain('distance(cameraPosition, (modelMatrix * vec4(effect.xyz, 1.0)).xyz) > effect.w ? 0.0 : fade');
  });

  it('reads the pictures\' curves and the distance the effect is dropped at, when the file has them', () => {
    expect(readGameBeams(environment)!.curves).toEqual({});
    expect(readGameBeams(environment)!.lodDrop).toBeNull();
    const told = readGameBeams({ ...environment, beam: { ...environment.beam, curves: { streak: 'srgb', distortion: 'linear' }, lodDrop: 160 } })!;
    expect(told.curves).toEqual({ streak: 'srgb', distortion: 'linear' });
    expect(told.lodDrop).toBe(160);
  });

  it('samples the pictures as sRGB bitmaps and the distortion map as numbers, or as the file\'s curves say', async () => {
    const THREE = await import('three');
    const read = readGameBeams(environment) as GameBeams;
    const spaces = (beams: GameBeams) => {
      const loaded = new Map<string, InstanceType<typeof THREE.Texture>>();
      const names = new Map(Object.entries(beams.pictures).map(([name, url]) => [url, name]));
      const built = gameBeams(THREE, beams, url => { const t = new THREE.Texture(); loaded.set(names.get(url)!, t); return t; }, () => 1);
      const out = Object.fromEntries([...loaded].map(([name, t]) => [name, t.colorSpace]));
      built.dispose();
      return out;
    };
    const pictures = { streak: 'a', distortion: 'b', ballBase: 'c', ballAlpha: 'd' };
    expect(spaces({ ...read, pictures })).toEqual({ streak: THREE.SRGBColorSpace, distortion: THREE.NoColorSpace, ballBase: THREE.SRGBColorSpace, ballAlpha: THREE.SRGBColorSpace });
    expect(spaces({ ...read, pictures, curves: { streak: 'linear', distortion: 'linear', ballBase: 'srgb', ballAlpha: 'linear' } }))
      .toEqual({ streak: THREE.NoColorSpace, distortion: THREE.NoColorSpace, ballBase: THREE.SRGBColorSpace, ballAlpha: THREE.NoColorSpace });
  });

  it('gives each system\'s shader its fade numbers, the beacon\'s place and the effect\'s drop distance in meters', async () => {
    const THREE = await import('three');
    const read = readGameBeams(environment) as GameBeams;
    const ball = { ...read.systems[1], fades: { nearCutoff: 0.5, nearRange: 1, farRange: 140, farCutoff: 160 } };
    const beams = gameBeams(THREE, { ...read, systems: [read.systems[0], ball], lodDrop: 160 }, () => new THREE.Texture(), () => 1);
    const uniforms = (name: string) => ((beams.group.getObjectByName(name) as InstanceType<typeof THREE.Mesh>).material as InstanceType<typeof THREE.ShaderMaterial>).uniforms;
    expect((uniforms('game-beam-ball')['fades'].value as InstanceType<typeof THREE.Vector4>).toArray()).toEqual([0.5, 1, 140, 160]);
    expect((uniforms('game-beam-column')['fades'].value as InstanceType<typeof THREE.Vector4>).toArray()).toEqual([0, 0.0001, 0.0001, 10000]);
    const effect = (uniforms('game-beam-column')['effect'].value as InstanceType<typeof THREE.Vector4>).toArray();
    expect(effect.slice(0, 3)).toEqual([1, 2, 3]);
    expect(effect[3]).toBeCloseTo(160 * 3.048, 9);
    expect(uniforms('game-beam-ball')['unitMeters'].value).toBeCloseTo(3.048, 9);
    beams.dispose();

    // Without a drop distance the effect is drawn from anywhere
    const always = gameBeams(THREE, read, () => new THREE.Texture(), () => 1);
    const material = (always.group.getObjectByName('game-beam-column') as InstanceType<typeof THREE.Mesh>).material as InstanceType<typeof THREE.ShaderMaterial>;
    expect((material.uniforms['effect'].value as InstanceType<typeof THREE.Vector4>).w).toBe(1e30);
    expect(material.vertexShader).toContain('tint.a * cameraFade(at)');
    always.dispose();
  });

  it('sends an emitter\'s starting count at the start of "main", before its rate\'s streaks', () => {
    const started: GameSystem = { ...column, emitters: [{ color: 'override1', count: 1, rate: constant(10) }] };
    // 0.05 s in: the rate has sent nothing yet (10 a second), the starting streak is there, at the path's foot
    expect(columnStreaks(column, 0.05, loop)).toEqual([]);
    const first = columnStreaks(started, 0.05, loop);
    expect(first).toHaveSize(1);
    expect(first[0].seconds).toBeCloseTo(0.05, 9);
    expect(first[0].up).toBeLessThanOrEqual(2.5);
    expect(first[0].up).toBeGreaterThan(2.5 - 4 * 0.05 - 1e-9);
    // Later the rate's streaks are the same ones as without the count, after the starting one (if it still lives)
    const rated = columnStreaks(column, 0.5, loop), both = columnStreaks(started, 0.5, loop);
    expect(both).toHaveSize(rated.length + 1);
    expect(both.slice(1)).toEqual(rated);
  });

  it('places the column and the sprites through the court model\'s matrix: the model does not sit at the scene\'s origin', async () => {
    const THREE = await import('three');
    for (const vertex of [quadVertex(NO_BEAM_FOG), spriteVertex(NO_BEAM_FOG)]) {
      // No place goes to the screen or to the fade by the camera's matrix alone
      expect(vertex).not.toContain('cameraFade(center)');
      expect(vertex).not.toContain('vec4 view = viewMatrix');
      expect(vertex).not.toContain('cameraPosition - center');
      expect(vertex).toContain('vec3 at = (modelMatrix * vec4(center, 1.0)).xyz;');
      expect(vertex).toContain('cameraFade(at)');
    }
    expect(quadVertex(NO_BEAM_FOG)).toContain('vec3 toCamera = normalize(cameraPosition - at);');
    expect(quadVertex(NO_BEAM_FOG)).toContain('vec3 world = at + ra * position.x * shape.x + rb * position.y * shape.y;');
    expect(spriteVertex(NO_BEAM_FOG)).toContain('vec4 view = modelViewMatrix * vec4(center, 1.0);');
    expect(spriteVertex(NO_BEAM_FOG)).toContain('view = modelViewMatrix * vec4(center + side * corner.x + other * corner.y, 1.0);');
    // The same sums on a model moved down by the court's floor: a streak at the file's (1, 2, 3) is drawn at the scene's (1, 2 - 152.4, 3)
    const model = new THREE.Group();
    model.position.y = -152.4;
    const beams = gameBeams(THREE, readGameBeams(environment) as GameBeams, () => new THREE.Texture(), () => 1);
    model.add(beams.group);
    model.updateMatrixWorld(true);
    const mesh = beams.group.getObjectByName('game-beam-column') as InstanceType<typeof THREE.Mesh>;
    expect(new THREE.Vector3(1, 2, 3).applyMatrix4(mesh.matrixWorld).toArray()).toEqual([1, 2 - 152.4, 3]);
    beams.dispose();
  });

  it('puts the pieces written in the court\'s axes in the see-through order by where their beacon stands', async () => {
    const THREE = await import('three');
    const read = readGameBeams(environment) as GameBeams;
    const glow: GameSystem = { ...read.systems[1], name: 'glow', model: undefined, billboard: 'camera', emitters: [{ color: 'override1', count: 1 }], pixel: { base: 'ballBase' } };
    const beams = gameBeams(THREE, { ...read, systems: [read.systems[0], glow] }, () => new THREE.Texture(), () => 1);

    for (const name of ['game-beam-column', 'game-beam-glow']) {
      expect(beams.group.getObjectByName(name)?.userData['sortPlace']).toEqual(read.beacons[0].position);
    }
    beams.dispose();
  });

  it('dims by the fog the systems the game fogs, when the scene has a fog, and no other', async () => {
    const THREE = await import('three');
    const read = readGameBeams(environment) as GameBeams;
    const fog = { gameFogSun: { value: new THREE.Vector3(0, 1, 0) }, gameFogB: { value: new THREE.Vector4(1, 1, 1, 1) } };
    const glow: GameSystem = { ...read.systems[1], name: 'glow', model: undefined, billboard: 'camera', emitters: [{ color: 'override1', count: 1 }], pixel: { base: 'ballBase' } };
    const systems = [{ ...read.systems[0], fog: true }, { ...glow, name: 'glow8a', fog: true }, { ...glow, name: 'glow9' }];
    const vertexOf = (beams: ReturnType<typeof gameBeams>, name: string) => ((beams.group.getObjectByName(name) as InstanceType<typeof THREE.Mesh>).material as InstanceType<typeof THREE.ShaderMaterial>);
    const fogged = gameBeams(THREE, { ...read, systems }, () => new THREE.Texture(), () => 1, 1, fog);
    // The tint's color times the fog's transmittance at the particle; the fog's own uniforms, shared with the scene's
    for (const name of ['game-beam-column', 'game-beam-glow8a']) {
      expect(vertexOf(fogged, name).vertexShader).toContain(BEAM_FOG);
      expect(vertexOf(fogged, name).vertexShader).toContain('tint.rgb * beamFog(at)');
      expect(vertexOf(fogged, name).uniforms['gameFogSun']).toBe(fog.gameFogSun);
    }
    expect(BEAM_FOG).toContain('vec3 beamFog(vec3 center) { vec3 through; beamHaze = gameFog(center, cameraPosition, through); return through; }');
    // A system the game does not fog keeps its light and takes none of the fog's uniforms
    expect(vertexOf(fogged, 'game-beam-glow9').vertexShader).toContain(NO_BEAM_FOG);
    expect(vertexOf(fogged, 'game-beam-glow9').vertexShader).not.toContain('gameFog(');
    expect(vertexOf(fogged, 'game-beam-glow9').uniforms['gameFogSun']).toBeUndefined();
    fogged.dispose();
    // Without a fog in the scene nothing is dimmed, whatever the file says
    const clear = gameBeams(THREE, { ...read, systems }, () => new THREE.Texture(), () => 1);
    expect(vertexOf(clear, 'game-beam-column').vertexShader).toContain(NO_BEAM_FOG);
    expect(vertexOf(clear, 'game-beam-column').uniforms['gameFogSun']).toBeUndefined();
    expect(NO_BEAM_FOG).toContain('vec3 beamFog(vec3 center) { return vec3(1.0); }');
    clear.dispose();
  });
});
