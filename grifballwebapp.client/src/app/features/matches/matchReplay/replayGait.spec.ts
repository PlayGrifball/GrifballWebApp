import { gaitAt, runSpeed, strideFeet, swingSeconds } from './replayGait';

describe('gaitAt', () => {
  it('leaves a player who stands still and is not swinging in the model\'s own stance', () => {
    const still = gaitAt(40, 0, null);

    expect(Object.values(still).map(Math.abs)).toEqual([0, 0, 0, 0, 0, 0]);
  });

  it('swings the legs opposite each other, a stride to the distance covered', () => {
    const quarter = gaitAt(strideFeet / 4, runSpeed, null);
    const threeQuarters = gaitAt(strideFeet * 0.75, runSpeed, null);
    const next = gaitAt(strideFeet * 1.25, runSpeed, null);

    // The left leg is furthest forward a quarter of the way through a stride, the right leg as far back
    expect(quarter.leftThigh).toBeCloseTo(0.75, 6);
    expect(quarter.rightThigh).toBeCloseTo(-0.75, 6);
    expect(threeQuarters.leftThigh).toBeCloseTo(-0.75, 6);
    expect(next.leftThigh).toBeCloseTo(quarter.leftThigh, 6);
    expect(quarter.lean).toBeGreaterThan(0);
    expect(quarter.twist).toBe(0);
  });

  it('bends a knee most as its leg comes forward, and never the wrong way', () => {
    const start = gaitAt(0, runSpeed, null);

    // At the start of a stride the left leg is coming forward, the right going back
    expect(start.leftKnee).toBeCloseTo(-1.15, 6);
    expect(start.rightKnee).toBeCloseTo(-0.2, 6);
    for (let feet = 0; feet < strideFeet; feet += 0.5) {
      const gait = gaitAt(feet, runSpeed, null);
      expect(gait.leftKnee).toBeLessThanOrEqual(0);
      expect(gait.rightKnee).toBeLessThanOrEqual(0);
    }
  });

  it('swings less the slower they go, and no wider past a run', () => {
    const walk = gaitAt(strideFeet / 4, runSpeed / 3, null);
    const sprint = gaitAt(strideFeet / 4, runSpeed * 2, null);

    expect(walk.leftThigh).toBeCloseTo(0.25, 6);
    expect(sprint.leftThigh).toBeCloseTo(0.75, 6);
  });

  it('bows and turns the body through a swing of the hammer, and stands it up again after', () => {
    const before = gaitAt(0, 0, -0.1);
    const middle = gaitAt(0, 0, swingSeconds / 2);
    const after = gaitAt(0, 0, swingSeconds);

    expect(middle.lean).toBeCloseTo(0.7, 6);
    expect(middle.twist).toBeCloseTo(0.55, 6);
    expect([before.lean, before.twist, after.lean, after.twist]).toEqual([0, 0, 0, 0]);
    // Standing through it: the legs stay put
    expect(Math.abs(middle.leftThigh)).toBe(0);
  });
});
