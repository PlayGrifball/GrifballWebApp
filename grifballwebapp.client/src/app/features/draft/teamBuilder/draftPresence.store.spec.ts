import { signal } from '@angular/core';
import { TestBed } from '@angular/core/testing';
import type { DraftDrag, PresenceSnapshot } from '@api/models';
import { LiveService, type DraftDragMessage } from '@core/live/live.service';
import { Subject } from 'rxjs';
import { DRAG_EXPIRES_MS, DRAG_REPEAT_MS, DraftPresenceStore } from './draftPresence.store';

describe('DraftPresenceStore', () => {
  let store: DraftPresenceStore;
  let drags: Subject<DraftDragMessage>;
  let presence: ReturnType<typeof signal<PresenceSnapshot | null>>;
  let live: { dragging: jasmine.Spy, dragEnded: jasmine.Spy };

  const drag = (over: Partial<DraftDrag> = {}): DraftDrag => ({ isTeam: false, personID: 7, overCaptainID: null, overPool: false, ...over });
  const seen = (connectionID: string, what: DraftDrag, seasonID = 5): DraftDragMessage =>
    ({ seen: { connectionID, seasonID, name: 'Name ' + connectionID, drag: what } });

  beforeEach(() => {
    jasmine.clock().install();
    drags = new Subject();
    presence = signal<PresenceSnapshot | null>(null);
    live = { dragging: jasmine.createSpy('dragging'), dragEnded: jasmine.createSpy('dragEnded') };
    TestBed.configureTestingModule({
      providers: [DraftPresenceStore, { provide: LiveService, useValue: { ...live, draftDrags: drags, presence } }],
    });
    store = TestBed.inject(DraftPresenceStore);
    store.show(5, 5);
  });

  afterEach(() => jasmine.clock().uninstall());

  it("shows others' drags on this season's board: what is dragged, and over what", () => {
    drags.next(seen('a', drag({ overCaptainID: 3 })));
    drags.next(seen('b', drag({ isTeam: true, personID: 9, overPool: true })));
    drags.next(seen('c', drag({ personID: 8 }), 6));

    expect(store.drags().map(d => d.connectionID)).toEqual(['a', 'b']);
    expect([...store.dragged().players]).toEqual([7]);
    expect([...store.dragged().teams]).toEqual([9]);
    expect([...store.targets()]).toEqual([3]);
    expect(store.overPool()).toBeTrue();
  });

  it('drops a drag once it ends', () => {
    drags.next(seen('a', drag()));

    drags.next({ ended: 'a' });

    expect(store.drags()).toEqual([]);
  });

  it('drops a drag not said again in time, counted from the last time it was', () => {
    drags.next(seen('a', drag()));
    jasmine.clock().tick(DRAG_EXPIRES_MS - 1);
    drags.next(seen('a', drag({ overPool: true })));
    jasmine.clock().tick(DRAG_EXPIRES_MS - 1);
    expect(store.drags()).toHaveSize(1);

    jasmine.clock().tick(1);

    expect(store.drags()).toEqual([]);
  });

  it("says the viewer's drag at the start, when what it is over changes, and again while it lasts", () => {
    store.start(false, 7);
    store.over(null, false);
    store.over(3, false);
    store.over(3, false);
    expect(live.dragging.calls.allArgs()).toEqual([[5, drag()], [5, drag({ overCaptainID: 3 })]]);

    jasmine.clock().tick(DRAG_REPEAT_MS);
    expect(live.dragging).toHaveBeenCalledTimes(3);

    store.end();
    store.end();
    jasmine.clock().tick(DRAG_REPEAT_MS);
    expect(live.dragging).toHaveBeenCalledTimes(3);
    expect(live.dragEnded).toHaveBeenCalledTimes(1);
  });

  it('says nothing of a drag that never started', () => {
    store.over(3, false);
    store.end();

    expect(live.dragging).not.toHaveBeenCalled();
    expect(live.dragEnded).not.toHaveBeenCalled();
  });

  it("ends the viewer's drag when the board moves to another season, or goes", () => {
    store.start(false, 7);
    store.show(6, 6);
    expect(live.dragEnded).toHaveBeenCalledTimes(1);

    store.start(false, 7);
    TestBed.resetTestingModule();
    expect(live.dragEnded).toHaveBeenCalledTimes(2);
  });

  it("gives who is on this board's page, as the footer has them", () => {
    expect(store.viewers()).toBeNull();
    const page = (path: string) => ({ path, subject: null, guests: 2, members: [{ userID: 1, name: 'One' }] });

    presence.set({ online: 6, members: 2, guests: 4, pages: [page('/season/6/draft'), page('/season/5/draft')] });

    expect(store.viewers()!.path).toBe('/season/5/draft');
  });
});
