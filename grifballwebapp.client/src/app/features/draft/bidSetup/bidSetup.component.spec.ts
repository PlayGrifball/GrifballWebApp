import { signal } from '@angular/core';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import type { BidDraftDto, LastBidDraftDto } from '@api/models';
import { BidDraftStore } from '../bidDraft/bidDraft.store';
import { bidDraft } from '../bidDraft/testBidDraft';
import { BidSetupComponent } from './bidSetup.component';

describe('BidSetupComponent', () => {
  let fixture: ComponentFixture<BidSetupComponent>;
  let store: { last: ReturnType<typeof signal<LastBidDraftDto | null | undefined>>, loadLast: jasmine.Spy, setMoney: jasmine.Spy, setValues: jasmine.Spy };
  const winter: LastBidDraftDto = { seasonID: 3, seasonName: 'Winter', prices: [{ personID: 11, name: 'Ace', price: 120, value: 60 }, { personID: 13, name: 'Cid', price: 70, value: 30 }], money: [{ captainID: 2, name: 'Rival', money: 380 }] };

  function render(board: BidDraftDto, last: LastBidDraftDto | null = null): void {
    const done = (_changes: unknown, saved: () => void) => saved();
    const last$ = signal<LastBidDraftDto | null | undefined>(undefined);
    const loadLast = (loaded?: (value: LastBidDraftDto | null) => void) => {
      last$.set(last);
      loaded?.(last);
    };
    store = { last: last$, loadLast: jasmine.createSpy('loadLast').and.callFake(loadLast), setMoney: jasmine.createSpy('setMoney').and.callFake(done), setValues: jasmine.createSpy('setValues').and.callFake(done) };
    TestBed.configureTestingModule({ imports: [BidSetupComponent], providers: [{ provide: BidDraftStore, useValue: store }] });
    fixture = TestBed.createComponent(BidSetupComponent);
    fixture.componentRef.setInput('board', board);
    fixture.detectChanges();
  }

  const el = () => fixture.nativeElement as HTMLElement;
  /** An element's text, each part of it apart. */
  const text = (element: Element | null): string => {
    const parts: string[] = [];
    const walk = document.createTreeWalker(element!, NodeFilter.SHOW_TEXT);
    while (walk.nextNode())
      parts.push(walk.currentNode.textContent!);
    return parts.join(' ').replace(/\s+/g, ' ').trim();
  };
  const box = (label: string) => el().querySelector<HTMLInputElement>(`input[aria-label="${label}"]`)!;
  const type = (label: string, value: string) => {
    box(label).value = value;
    box(label).dispatchEvent(new Event('input'));
    fixture.detectChanges();
  };
  const button = (label: string) => Array.from(el().querySelectorAll('button')).find(b => text(b) === label)!;
  const click = (label: string) => {
    button(label).click();
    fixture.detectChanges();
  };

  it("has a box for each captain, empty at the season's amount until staff type a number, and saves the changed ones", () => {
    const board = bidDraft({ stage: 'Waiting' });
    render({ ...board, teams: [board.teams[0], { ...board.teams[1], budget: 380, typedMoney: 380 }] });

    expect([box('Money of Cap').value, box('Money of Rival').value]).toEqual(['', '380']);
    expect(box('Money of Cap').placeholder).toBe('600');
    expect(button('Save Money').disabled).toBeTrue();

    type('Money of Cap', '420');
    type('Money of Rival', '');
    expect(box('Money of Rival').placeholder).toBe('600');
    click('Save Money');

    expect(store.setMoney.calls.first().args[0]).toEqual([{ teamID: 1, money: 420 }, { teamID: 2, money: null }]);
    expect(button('Save Money').disabled).toBeTrue();
  });

  it('says what a team has spent and bid, the least its money can be', () => {
    render(bidDraft({ stage: 'Waiting' }));

    expect(text(el())).toContain('100 spent and bid');
    expect(box('Money of Cap').min).toBe('100');
  });

  it("asks to check the money of a team with a new captain, which keeping it answers, locked or not", () => {
    const board = bidDraft({ stage: 'Waiting' });
    const teams = [{ ...board.teams[0], budget: 380, typedMoney: 380, checkMoney: true }, board.teams[1]];
    render({ ...board, teams });
    expect(text(el())).toContain('New captain: check it');
    click('Keep 380');
    expect(store.setMoney.calls.first().args[0]).toEqual([{ teamID: 1, money: 380 }]);

    fixture.componentRef.setInput('board', { ...board, teams, stage: 'Bidding' });
    fixture.detectChanges();
    expect(text(el().querySelector('.notice'))).toBe('Reds has a new captain, Cap. It kept its money, 380: check it. Unlock the captains to change it. Keep 380');
    expect(el().querySelector('input')).toBeNull();
    click('Keep 380');
    expect(store.setMoney).toHaveBeenCalledTimes(2);
  });

  it("lets staff set the players' values, the changed ones saved, and none for a captain", () => {
    render(bidDraft({ stage: 'Waiting' }));
    expect(button('Save Values').disabled).toBeTrue();
    expect(box('Value of Cap')).toBeNull();

    type('Value of Cid', '');
    type('Value of Ace', '80');
    click('Save Values');

    expect(store.setValues.calls.first().args[0]).toEqual([{ personID: 11, value: 80 }, { personID: 13, value: null }]);
    expect(button('Save Values').disabled).toBeTrue();
  });

  it("fills the empty values with half of what was paid in the league's last bid draft, shown before they are saved, never over one that is set", () => {
    const board = bidDraft({ stage: 'Waiting' });
    render(board, winter);
    expect(text(el())).toContain('Had 380 in Winter');
    type('Value of Bee', '40');

    click('Fill Empty Values from Winter');

    expect([box('Value of Ace').value, box('Value of Bee').value, box('Value of Cid').value]).toEqual(['60', '40', '595']);
    expect(text(el())).toContain('1 filled in with half of what was paid in Winter. Check them, then save.');
    expect(text(el())).toContain('Ace Paid 120 in Winter');
    expect(store.setValues).not.toHaveBeenCalled();

    // Another commissioner gives Ace a value meanwhile: the price doesn't go over it
    fixture.componentRef.setInput('board', { ...board, players: board.players.map(p => p.name === 'Ace' ? { ...p, value: 90 } : p) });
    fixture.detectChanges();
    click('Save Values');
    expect(store.setValues.calls.first().args[0]).toEqual([{ personID: 12, value: 40 }]);
    expect(text(el())).not.toContain('Paid 120 in Winter');
  });

  it('sends only what is still on the board, and loses nothing typed', () => {
    const board = bidDraft({ stage: 'Waiting' });
    render(board, winter);
    const answers: (() => void)[] = [];
    const later = (_changes: unknown, saved: () => void) => { answers.push(saved); };
    store.setValues.and.callFake(later);
    store.setMoney.and.callFake(later);
    type('Money of Cap', '420');
    type('Money of Rival', '380');
    type('Value of Bee', '40');
    click('Fill Empty Values from Winter');

    // Ace is made a captain, and Rival's team taken apart
    fixture.componentRef.setInput('board', { ...board, teams: [board.teams[0]], players: board.players.filter(p => p.name !== 'Ace') });
    fixture.detectChanges();
    click('Save Values');
    click('Save Money');
    expect(store.setValues.calls.mostRecent().args[0]).toEqual([{ personID: 12, value: 40 }]);
    expect(store.setMoney.calls.mostRecent().args[0]).toEqual([{ teamID: 1, money: 420 }]);

    // Typed while it is saved, and typed for one who comes back: both are still there
    type('Value of Bee', '50');
    answers.forEach(saved => saved());
    fixture.componentRef.setInput('board', board);
    fixture.detectChanges();
    expect([box('Value of Bee').value, box('Value of Ace').value, box('Money of Rival').value]).toEqual(['50', '120', '380']);
  });

  it('says when there is nothing to fill, and offers nothing without an earlier bid draft', () => {
    render(bidDraft({ stage: 'Waiting' }), { ...winter, prices: [] });
    click('Fill Empty Values from Winter');
    expect(text(el())).toContain('No player without a value was bought in Winter.');

    TestBed.resetTestingModule();
    render(bidDraft({ stage: 'Waiting' }));
    expect(button('Fill Empty Values from Winter')).toBeUndefined();
  });

  it('says what does not fit before the captains are locked, and that they can be all the same', () => {
    render(bidDraft({ stage: 'Waiting', beforeLocking: ['1 player for 6 places.'] }));

    expect(text(el().querySelector('.notice'))).toBe('Check before locking the captains 1 player for 6 places. Locking them is still allowed.');
  });
});
