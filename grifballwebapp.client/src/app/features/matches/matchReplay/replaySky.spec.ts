import { linear, readEnvironment, SKY_HEIGHT, skyBackground, SUN_INTENSITY_DEFAULT, SUN_INTENSITY_MAX, SUN_INTENSITY_MIN, SUN_LOWEST, sunDirection, sunIntensity } from './replaySky';

describe('readEnvironment', () => {
  const whole = {
    sky: { zenith: [0.1, 0.2, 0.5], horizon: [0.8, 0.5, 0.3] },
    sun: { direction: [0.6, 0.5, 0.2], color: [1, 0.8, 0.6], intensity: 9 },
    ambient: [0.2, 0.2, 0.3],
    timeOfDay: 13.5,
    source: 'level-template-probe',
  };

  it('reads what the render service writes', () => {
    expect(readEnvironment(whole)).toEqual({
      zenith: [0.1, 0.2, 0.5],
      horizon: [0.8, 0.5, 0.3],
      sun: { direction: [0.6, 0.5, 0.2], color: [1, 0.8, 0.6], intensity: 9 },
      ambient: [0.2, 0.2, 0.3],
    });
  });

  it('finds nothing in what is not an environment', () => {
    for (const raw of [undefined, null, 3, 'sky', [], {}, { sky: null, sun: null }]) expect(readEnvironment(raw)).toBeNull();
  });

  it('leaves out every field that is not three finite numbers, and keeps the rest', () => {
    const bad = {
      sky: { zenith: [1, 2], horizon: [0.8, 0.5, 0.3] },
      sun: { direction: [0, 1, 0], color: [1, 'x', 1], intensity: Infinity },
      ambient: [1, 2, Number.NaN],
    };
    expect(readEnvironment(bad)).toEqual({ zenith: [0.8, 0.5, 0.3], horizon: [0.8, 0.5, 0.3], sun: { direction: [0, 1, 0] } });
  });

  it('gives a sky with only one end known that color throughout', () => {
    expect(readEnvironment({ sky: { zenith: [0, 0, 1] } })).toEqual({ zenith: [0, 0, 1], horizon: [0, 0, 1] });
  });

  it('takes the way to the sun from the map\'s own sun when the file carries the game\'s sky, not from the level\'s probe', () => {
    // Sigma Stadium's file: its level's sun (the probe's brightest spot, 18.5 degrees up) and its map's (yaw 210, pitch 35: 55 up)
    const file = {
      sun: { direction: [0.5872, 0.3175, -0.7446], color: [1, 0.3633, 0.0287], intensity: 45.806 },
      dws: { sun: { latitudeModifier: 65, azimuth: 230 } },
      mapLighting: { sunDirection: { yaw: 210, pitch: 35 } },
    };
    const sun = readEnvironment(file)!.sun!;
    [0.497, 0.819, -0.287].forEach((along, axis) => expect(sun.direction[axis]).toBeCloseTo(along, 3));
    expect([sun.color, sun.intensity]).withContext('its color and strength stay the probe\'s').toEqual([[1, 0.3633, 0.0287], 45.806]);
    // Another probe under the same map: the same way to the sun
    expect(readEnvironment({ ...file, sun: { ...file.sun, direction: [0.5631, 0.4157, -0.7142] } })!.sun!.direction).toEqual(sun.direction);
  });

  it('ignores a sun with no direction, or one of no length', () => {
    expect(readEnvironment({ sun: { color: [1, 1, 1] } })).toBeNull();
    expect(readEnvironment({ sun: { direction: [0, 0, 0] }, ambient: [1, 1, 1] })).toEqual({ ambient: [1, 1, 1] });
  });
});

describe('sunIntensity', () => {
  it('keeps the probe\'s unknown units within bounds, and uses the default without a number', () => {
    expect(sunIntensity(undefined)).toBe(SUN_INTENSITY_DEFAULT);
    expect(sunIntensity(0.01)).toBe(SUN_INTENSITY_MIN);
    expect(sunIntensity(1)).toBe(1);
    expect(sunIntensity(500)).toBe(SUN_INTENSITY_MAX);
  });
});

describe('linear', () => {
  it('is the file\'s color as it is, light above 1 included', async () => {
    const THREE = await import('three');
    const color = linear(THREE, [0.25, 2, 0]);
    expect([color.r, color.g, color.b]).toEqual([0.25, 2, 0]);
  });
});

describe('sunDirection', () => {
  it('is a unit vector toward the sun, as given when it is high enough', async () => {
    const THREE = await import('three');
    const toward = sunDirection(THREE, [0, 4, 0]);
    expect([toward.x, toward.y, toward.z]).toEqual([0, 1, 0]);
  });

  it('lifts a sun lower than the lowest allowed, on the same bearing', async () => {
    const THREE = await import('three');
    const toward = sunDirection(THREE, [3, -0.2, 4]);
    expect(toward.length()).toBeCloseTo(1, 6);
    expect(toward.y).toBeCloseTo(SUN_LOWEST, 6);
    expect(toward.x / toward.z).toBeCloseTo(0.75, 6);
  });

  it('puts a sun straight below, which has no bearing, straight up', async () => {
    const THREE = await import('three');
    const toward = sunDirection(THREE, [0, -1, 0]);
    expect([toward.x, toward.y, toward.z]).toEqual([0, 1, 0]);
  });
});

describe('skyBackground', () => {
  it('is a gradient from the zenith at the top to the horizon\'s color from the horizon down, mapped round the view', async () => {
    const THREE = await import('three');
    const texture = skyBackground(THREE, [0, 0, 1], [1, 1, 1]);
    const picture = texture.image as HTMLCanvasElement;
    expect([picture.width, picture.height]).toEqual([1, SKY_HEIGHT]);
    expect(texture.mapping).toBe(THREE.EquirectangularReflectionMapping);
    expect(texture.colorSpace).toBe(THREE.SRGBColorSpace);
    const pixel = (y: number) => [...picture.getContext('2d')!.getImageData(0, y, 1, 1).data];
    expect(pixel(0)[2]).toBeGreaterThan(pixel(0)[0]);
    expect(pixel(SKY_HEIGHT - 1)).toEqual([255, 255, 255, 255]);
    texture.dispose();
  });
});
