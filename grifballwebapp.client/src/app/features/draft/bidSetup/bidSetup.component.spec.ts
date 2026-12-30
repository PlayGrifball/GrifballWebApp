import { ComponentFixture, TestBed } from '@angular/core/testing';
import type { BidDraftDto } from '@api/models';
import { BidDraftStore } from '../bidDraft/bidDraft.store';
import { bidDraft } from '../bidDraft/testBidDraft';
import { BidSetupComponent } from './bidSetup.component';

describe('BidSetupComponent', () => {
  let fixture: ComponentFixture<BidSetupComponent>;
  let store: { setMoney: jasmine.Spy, setValues: jasmine.Spy };

  function render(board: BidDraftDto): void {
    const done = (_changes: unknown, saved: () => void) => saved();
    store = { setMoney: jasmine.createSpy('setMoney').and.callFake(done), setValues: jasmine.createSpy('setValues').and.callFake(done) };
    TestBed.configureTestingModule({ imports: [BidSetupComponent], providers: [{ provide: BidDraftStore, useValue: store }] });
    fixture = TestBed.createComponent(BidSetupComponent);
    fixture.componentRef.setInput('board', board);
    fixture.detectChanges();
  }

  const el = () => fixture.nativeElement as HTMLElement;
  const text = (element: Element | null) => (element?.textContent ?? '').replace(/\s+/g, ' ').trim();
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

  it("has a box for each captain, at the season's amount until staff type another, and saves the changed ones", () => {
    const board = bidDraft({ stage: 'Waiting' });
    render({ ...board, teams: [board.teams[0], { ...board.teams[1], budget: 380, typedMoney: 380 }] });

    expect([box('Money of Cap').value, box('Money of Rival').value]).toEqual(['600', '380']);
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

    expect(store.setValues.calls.first().args[0]).toEqual([{ personID: 13, value: null }, { personID: 11, value: 80 }]);
    expect(button('Save Values').disabled).toBeTrue();
  });

  it('says what does not fit before the captains are locked, and that they can be all the same', () => {
    render(bidDraft({ stage: 'Waiting', beforeLocking: ['1 player for 6 places.'] }));

    expect(text(el().querySelector('.notice'))).toBe('Check before locking the captains 1 player for 6 places. Locking them is still allowed.');
  });
});
