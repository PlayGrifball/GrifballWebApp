import { awakeFor, ReplayIdle } from './replayIdle';

describe('ReplayIdle', () => {
  beforeEach(() => jasmine.clock().install());
  afterEach(() => jasmine.clock().uninstall());

  it('is awake until nothing was done for a while', () => {
    const idle = new ReplayIdle();
    idle.stir();
    jasmine.clock().tick(awakeFor - 1);
    idle.stir();
    jasmine.clock().tick(awakeFor - 1);
    expect(idle.awake()).toBeTrue();
    jasmine.clock().tick(1);
    expect(idle.awake()).toBeFalse();
    idle.stir();
    expect(idle.awake()).toBeTrue();
  });

  it('rests at once when told, and says no more once let go of', () => {
    const idle = new ReplayIdle();
    idle.stir();
    idle.rest();
    expect(idle.awake()).toBeFalse();
    idle.stir();
    idle.dispose();
    jasmine.clock().tick(awakeFor * 2);
    expect(idle.awake()).toBeTrue();
  });
});
