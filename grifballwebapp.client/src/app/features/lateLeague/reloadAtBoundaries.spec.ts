import { signal } from '@angular/core';
import { TestBed } from '@angular/core/testing';
import { reloadAtBoundaries } from './reloadAtBoundaries';

describe('reloadAtBoundaries', () => {
  const now = new Date('2026-12-01T12:00:00Z');
  const at = (seconds: number) => new Date(now.getTime() + seconds * 1000).toISOString();
  let reload: jasmine.Spy;

  beforeEach(() => {
    jasmine.clock().install();
    jasmine.clock().mockDate(now);
    reload = jasmine.createSpy('reload');
  });

  afterEach(() => jasmine.clock().uninstall());

  const watch = (times: ReturnType<typeof signal<string[]>>) => {
    TestBed.runInInjectionContext(() => reloadAtBoundaries(times, reload));
    TestBed.tick();
  };

  it('loads again just after the next boundary, and not before', () => {
    watch(signal([at(-60), at(30), at(90)]));

    jasmine.clock().tick(30_000);
    expect(reload).not.toHaveBeenCalled();
    jasmine.clock().tick(1_000);
    expect(reload).toHaveBeenCalledTimes(1);
  });

  it('waits for the following boundary once the times have changed', () => {
    const times = signal([at(30)]);
    watch(times);

    times.set([at(120)]);
    TestBed.tick();
    jasmine.clock().tick(60_000);
    expect(reload).not.toHaveBeenCalled();
    jasmine.clock().tick(61_000);
    expect(reload).toHaveBeenCalledTimes(1);
  });

  it('does nothing when every boundary is past', () => {
    watch(signal([at(-60)]));

    jasmine.clock().tick(10_000_000);

    expect(reload).not.toHaveBeenCalled();
  });

  it('waits no more than a timer can, then loads again to wait on', () => {
    watch(signal([at(60 * 60 * 24 * 365)]));

    jasmine.clock().tick(2_147_000_000);

    expect(reload).toHaveBeenCalledTimes(1);
  });
});
