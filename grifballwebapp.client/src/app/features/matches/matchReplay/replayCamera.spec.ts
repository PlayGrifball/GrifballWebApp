import { aimOf, chaseAhead, chaseBack, chaseShot, chaseUp, eyeAcross, eyeFieldOfView, eyeHeight, eyeShot } from './replayCamera';

describe('aimOf', () => {
  it('points along +x at no turn, into the screen (-z) a quarter turn on, and up with the pitch', () => {
    const near = (got: number[], want: number[]) => got.forEach((value, i) => expect(value).toBeCloseTo(want[i], 6));
    near(aimOf(0, 0), [1, 0, 0]);
    near(aimOf(Math.PI / 2, null), [0, 0, -1]);
    near(aimOf(0, Math.PI / 6), [Math.cos(Math.PI / 6), 0.5, 0]);
    // Never straight up or down: there would be no way ahead
    expect(aimOf(0, Math.PI / 2)[0]).toBeGreaterThan(0.1);
    expect(aimOf(0, -Math.PI / 2)[1]).toBeGreaterThan(-1);
  });
});

describe('chaseShot', () => {
  it('rides behind and above the player, looking past them the way they aim', () => {
    const shot = chaseShot([10, 0, 5], 0, 0);

    expect(shot.position).toEqual([10 - chaseBack, chaseUp, 5]);
    expect(shot.target[0]).toBeCloseTo(10 + chaseAhead, 6);
    expect(shot.target[1]).toBeCloseTo(eyeHeight, 6);
    expect(shot.target[2]).toBeCloseTo(5, 6);
  });

  it('swings round with them, and stays level behind them when they look down', () => {
    const turned = chaseShot([0, 0, 0], Math.PI / 2, -0.5);

    expect(turned.position[0]).toBeCloseTo(0, 6);
    expect(turned.position[1]).toBe(chaseUp);
    expect(turned.position[2]).toBeCloseTo(chaseBack, 6);
    // They look down: so does the camera
    expect(turned.target[1]).toBeLessThan(eyeHeight);
  });
});

describe('eyeShot', () => {
  it('sits at the player\'s eyes and looks the way they aim', () => {
    const shot = eyeShot([2, 1, 3], 0, 0.3);

    expect(shot.position).toEqual([2, 1 + eyeHeight, 3]);
    expect(shot.target[0]).toBeCloseTo(2 + Math.cos(0.3), 6);
    expect(shot.target[1]).toBeCloseTo(1 + eyeHeight + Math.sin(0.3), 6);
    expect(shot.target[2]).toBeCloseTo(3, 6);
  });
});

describe('eyeFieldOfView', () => {
  it('keeps the game\'s 78 degrees across whatever the view\'s shape', () => {
    expect(eyeFieldOfView(1)).toBeCloseTo(78, 6);
    // On a 16:9 view, 78 across is about 49 from top to bottom
    const tall = eyeFieldOfView(16 / 9);
    expect(tall).toBeCloseTo(48.98, 2);
    const across = (2 * Math.atan(Math.tan((tall * Math.PI) / 360) * (16 / 9)) * 180) / Math.PI;
    expect(across).toBeCloseTo(eyeAcross, 6);
    // A view with no size yet is taken as square
    expect(eyeFieldOfView(0)).toBeCloseTo(78, 6);
  });
});
