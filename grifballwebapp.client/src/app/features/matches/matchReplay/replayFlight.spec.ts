import { fastestPace, flightPace, ReplayFlight, slowestPace } from './replayFlight';

const rounded = (by: readonly number[]) => by.map(v => Math.round(v * 1000) / 1000 || 0);

describe('ReplayFlight', () => {
  it('goes the way it looks, up and down too, and aside and up as a key says', () => {
    const flight = new ReplayFlight(false);
    // Along -z, level
    flight.aim([0, 0, -1]);
    flight.press('KeyW', false);
    expect(rounded(flight.step(1).by)).toEqual([0, 0, -flightPace]);
    // Along +x, half up
    flight.aim([Math.SQRT1_2, Math.SQRT1_2, 0]);
    expect(rounded(flight.step(1).by)).toEqual(rounded([flightPace * Math.SQRT1_2, flightPace * Math.SQRT1_2, 0]));
    flight.release('KeyW', false);
    flight.press('KeyD', false);
    // To the right of +x is +z
    expect(rounded(flight.step(1).by)).toEqual([0, 0, flightPace]);
    flight.release('KeyD', false);
    flight.press('KeyE', false);
    expect(rounded(flight.step(1).by)).toEqual([0, flightPace, 0]);
  });

  it('is no faster with two keys than with one, three times as fast with Shift, and still with opposite ones', () => {
    const flight = new ReplayFlight(false);
    flight.press('KeyW', false);
    flight.press('KeyD', false);
    expect(Math.hypot(...flight.step(1).by)).toBeCloseTo(flightPace, 6);
    flight.press('KeyD', true);
    expect(Math.hypot(...flight.step(1).by)).toBeCloseTo(flightPace * 3, 6);
    flight.letGo();
    flight.press('KeyA', false);
    flight.press('KeyD', false);
    expect(rounded(flight.step(1).by)).toEqual([0, 0, 0]);
    flight.press('KeyP', false);
    expect(rounded(flight.step(1).by)).toEqual([0, 0, 0]);
  });

  it('gathers speed and comes to rest smoothly, the same whatever the frame rate', () => {
    const gone = (steps: number) => {
      const flight = new ReplayFlight();
      flight.press('KeyE', false);
      for (let i = 0; i < steps; i++) flight.step(0.5 / steps);
      return flight.step(0.001).by[1] * 1000;
    };
    expect(gone(10)).toBeCloseTo(gone(100), 6);
    const flight = new ReplayFlight();
    flight.press('KeyE', false);
    const first = flight.step(0.016).by[1];
    expect(first).toBeGreaterThan(0);
    expect(first).toBeLessThan(flightPace * 0.016 * 0.3);
    for (let i = 0; i < 100; i++) flight.step(0.016);
    expect(flight.step(0.016).by[1]).toBeCloseTo(flightPace * 0.016, 3);
    flight.release('KeyE', false);
    expect(flight.step(0.016).by[1]).toBeGreaterThan(0);
    for (let i = 0; i < 100; i++) flight.step(0.016);
    expect(flight.step(0.016).by).toEqual([0, 0, 0]);
  });

  it('turns as it is dragged, never over the top', () => {
    const flight = new ReplayFlight();
    flight.look(100, 50, 0.005);
    expect([flight.step(0).turn, flight.step(0).tilt]).toEqual([-0.5, -0.25]);
    flight.look(0, -9000, 0.005);
    expect(flight.step(0).tilt).toBe(1.5);
    // Straight down, as the camera above the court looks
    flight.aim([0, -1, 0]);
    expect(flight.step(0).tilt).toBe(-1.5);
  });

  it('changes its speed with the wheel, by pixels or by lines, within bounds', () => {
    const flight = new ReplayFlight();
    flight.wheel(-100, false);
    expect(flight.pace()).toBeGreaterThan(flightPace);
    flight.wheel(100, false);
    expect(flight.pace()).toBeCloseTo(flightPace, 6);
    flight.wheel(-3, true);
    expect(flight.pace()).toBeGreaterThan(flightPace * 1.1);
    flight.wheel(-1e5, false);
    expect(flight.pace()).toBe(fastestPace);
    flight.wheel(1e5, false);
    expect(flight.pace()).toBe(slowestPace);
  });

  it('is pushed by a stick as far as it is pushed, until it is let go of', () => {
    const flight = new ReplayFlight(false);
    flight.push('thumb', [0, 0, 0.5]);
    expect(rounded(flight.step(1).by)).toEqual([0, 0, -flightPace / 2]);
    flight.boosted = true;
    expect(rounded(flight.step(1).by)).toEqual([0, 0, -flightPace * 1.5]);
    flight.push('thumb', [0, 0, 0]);
    expect(flight.step(1).by).toEqual([0, 0, 0]);
  });
});
