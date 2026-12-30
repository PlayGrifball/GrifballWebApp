import { signal } from '@angular/core';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import { provideRouter } from '@angular/router';
import type { BidDraftDto } from '@api/models';
import { AccountService } from '@core/auth/account.service';
import { chooseOption } from '@shared/testing/matSelect';
import { BidDraftComponent, timeLeft } from './bidDraft.component';
import { BidDraftStore } from './bidDraft.store';
import { bidDraft, bidPlayer } from './testBidDraft';

describe('BidDraftComponent', () => {
  let fixture: ComponentFixture<BidDraftComponent>;
  let store: { teams: () => Map<number, unknown>, clockAhead: () => number, bid: jasmine.Spy, removeBid: jasmine.Spy, setValues: jasmine.Spy };

  /** The bid draft as `personID` sees it, staff or not. */
  function render(board: BidDraftDto, personID: number | null, staff = false): void {
    store = {
      teams: () => new Map(board.teams.map(t => [t.teamID, t])),
      clockAhead: () => 0,
      bid: jasmine.createSpy('bid'),
      removeBid: jasmine.createSpy('removeBid'),
      setValues: jasmine.createSpy('setValues').and.callFake((_values: unknown, saved: () => void) => saved()),
    };
    TestBed.configureTestingModule({
      imports: [BidDraftComponent],
      providers: [
        provideRouter([]),
        { provide: BidDraftStore, useValue: store },
        { provide: AccountService, useValue: { isEventOrganizer: signal(staff), personID: signal(personID) } },
      ],
    });
    fixture = TestBed.createComponent(BidDraftComponent);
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
  const row = (name: string) => Array.from(el().querySelectorAll('.player')).find(r => text(r).startsWith(name))!;
  const click = (label: string) => {
    el().querySelector<HTMLButtonElement>(`button[aria-label="${label}"]`)!.click();
    fixture.detectChanges();
  };
  const type = (label: string, value: string, event: string) => {
    const input = el().querySelector<HTMLInputElement>(`input[aria-label="${label}"]`)!;
    input.value = value;
    input.dispatchEvent(new Event(event));
    fixture.detectChanges();
  };

  it('shows a visitor the bids, with nothing to do', () => {
    render(bidDraft(), null);

    expect(text(row('Ace'))).toMatch(/^Ace 100 Reds 0:4[23]$/);
    expect(text(row('Bee'))).toBe('Bee No bid yet');
    expect(text(row('Cid'))).toBe('Cid Value 595 No bid yet');
    expect(el().querySelectorAll('button, input')).toHaveSize(0);
    expect(row('Cap')).toBeUndefined();
  });

  it("lets a captain bid with their money, the lowest bid unless they type another", () => {
    render(bidDraft(), 2);

    expect(text(el().querySelector('.money'))).toBe('Blues : 600 left of 600, 3 places to fill, next bid 580 at most');
    click('Bid on Ace');
    type('Your bid on Bee', '75', 'input');
    click('Bid on Bee');
    click('Bid on Bee');

    expect(store.bid.calls.allArgs()).toEqual([[11, 110, 2], [12, 75, 2], [12, 10, 2]]);
    expect(text(row('Cid'))).toContain('Not enough money');
    expect(el().querySelector('mat-select')).toBeNull();
  });

  /** Someone else's bid on Ace comes in: 200 now. */
  const outbid = (board: BidDraftDto) => {
    fixture.componentRef.setInput('board', { ...board, players: [{ ...board.players[0], highestBid: 200, lowestBid: 210 }] });
    fixture.detectChanges();
  };
  const aceBid = () => el().querySelector<HTMLInputElement>('input[aria-label="Your bid on Ace"]')!;

  it('bids what was typed, not more, when someone bids meanwhile', () => {
    const board = bidDraft();
    render(board, 2);
    type('Your bid on Ace', '120', 'input');
    outbid(board);

    click('Bid on Ace');

    expect(store.bid).toHaveBeenCalledOnceWith(11, 120, 2);
  });

  it('leaves the box as it is typed in, whoever bids meanwhile', () => {
    const board = bidDraft();
    render(board, 2);
    type('Your bid on Ace', '25', 'input');
    outbid(board);
    expect(aceBid().value).toBe('25');

    type('Your bid on Ace', '250', 'input');
    aceBid().dispatchEvent(new KeyboardEvent('keyup', { key: 'Enter' }));

    expect(store.bid).toHaveBeenCalledOnceWith(11, 250, 2);
  });

  it('keeps an emptied box empty, with no bid to make', () => {
    const board = bidDraft();
    render(board, 2);
    type('Your bid on Ace', '', 'input');
    outbid(board);

    expect(aceBid().value).toBe('');
    expect(aceBid().placeholder).toBe('210');
    expect(el().querySelector<HTMLButtonElement>('button[aria-label="Bid on Ace"]')!.disabled).toBeTrue();
    aceBid().dispatchEvent(new KeyboardEvent('keyup', { key: 'Enter' }));
    expect(store.bid).not.toHaveBeenCalled();
  });

  it('holds the number after a bid too, at the lowest once the board is in, until the box is left', () => {
    const board = bidDraft();
    const lowest = (lowestBid: number) => {
      fixture.componentRef.setInput('board', { ...board, players: [{ ...board.players[0], highestBid: lowestBid - 10, lowestBid }] });
      fixture.detectChanges();
      return aceBid().value;
    };
    render(board, 2);
    aceBid().dispatchEvent(new FocusEvent('focusin', { bubbles: true }));
    type('Your bid on Ace', '120', 'input');
    aceBid().dispatchEvent(new KeyboardEvent('keyup', { key: 'Enter' }));
    fixture.detectChanges();
    expect(aceBid().value).toBe('120');

    // Refused, and the board says why: 160 now. Then someone else bids
    expect(lowest(160)).toBe('160');
    expect(lowest(260)).toBe('160');
    aceBid().dispatchEvent(new KeyboardEvent('keyup', { key: 'Enter' }));
    expect(store.bid.calls.allArgs()).toEqual([[11, 120, 2], [11, 160, 2]]);

    aceBid().dispatchEvent(new FocusEvent('focusout', { bubbles: true }));
    fixture.detectChanges();
    expect(aceBid().value).toBe('260');
  });

  it('holds the number sent until the answer to that bid, not any board', () => {
    const board = bidDraft();
    render(board, 2);
    aceBid().dispatchEvent(new FocusEvent('focusin', { bubbles: true }));
    type('Your bid on Ace', '120', 'input');
    aceBid().dispatchEvent(new KeyboardEvent('keyup', { key: 'Enter' }));
    fixture.detectChanges();

    // A bid on Bee comes in first: Ace is as it was
    fixture.componentRef.setInput('board', { ...board, players: [board.players[0], { ...board.players[1], highestBid: 20, lowestBid: 30, teamID: 1 }] });
    fixture.detectChanges();
    expect(aceBid().value).toBe('120');

    // Then the answer: Ace is at 150, the bid is refused
    fixture.componentRef.setInput('board', { ...board, players: [{ ...board.players[0], highestBid: 150, lowestBid: 160 }] });
    fixture.detectChanges();
    expect(aceBid().value).toBe('160');
  });

  it('starts from the lowest again after leading on a player and being outbid', () => {
    const board = bidDraft();
    render(board, 2);
    aceBid().dispatchEvent(new FocusEvent('focusin', { bubbles: true }));
    aceBid().dispatchEvent(new KeyboardEvent('keyup', { key: 'Enter' }));
    // Theirs now: the box is gone, and with it the focus
    fixture.componentRef.setInput('board', { ...board, players: [{ ...board.players[0], teamID: 2, highestBid: 110, lowestBid: 120 }] });
    fixture.detectChanges();
    expect(aceBid()).toBeNull();
    outbid(board);

    expect(aceBid().value).toBe('210');
  });

  it('holds the number still from the moment the box is entered until it is left', () => {
    const board = bidDraft();
    render(board, 2);
    const button = el().querySelector('button[aria-label="Bid on Ace"]');
    aceBid().dispatchEvent(new FocusEvent('focusin', { bubbles: true }));
    outbid(board);
    expect(aceBid().value).toBe('110');
    // On to its own button: the number read there is the one bid
    aceBid().dispatchEvent(new FocusEvent('focusout', { bubbles: true, relatedTarget: button }));
    fixture.detectChanges();
    expect(aceBid().value).toBe('110');

    aceBid().dispatchEvent(new FocusEvent('focusout', { bubbles: true }));
    fixture.detectChanges();
    expect(aceBid().value).toBe('210');
  });

  it('has nothing to bid with on a player the captain leads, or with no place left', () => {
    render(bidDraft(), 1);
    expect(text(row('Ace'))).toContain('Highest bid');
    expect(row('Ace').classList).toContain('mine');

    TestBed.resetTestingModule();
    const board = bidDraft();
    render({ ...board, teams: [board.teams[0], { ...board.teams[1], placesLeft: 0 }] }, 2);
    expect(text(row('Bee'))).toContain('No place left');
  });

  it('lets staff bid for the captain they choose, and take a bid away', () => {
    render(bidDraft(), 99, true);
    click("Take the bid on Ace away");
    expect(el().querySelector('input')).toBeNull();

    chooseOption(fixture, el().querySelector('mat-select')!, 'Blues');
    click('Bid on Bee');
    fixture.componentInstance.bid(fixture.componentInstance.players()[2]);

    expect(store.removeBid).toHaveBeenCalledOnceWith(11);
    expect(store.bid).toHaveBeenCalledOnceWith(12, 10, 2);
  });

  it('counts no time for a player without a bid', () => {
    render(bidDraft(), null);
    const [, bee] = fixture.componentInstance.players();

    expect(fixture.componentInstance.left(bee)).toBe('');
    expect(fixture.componentInstance.cannotBid(bee)).toBe('Choose a captain');
  });

  it('says a paused bid is paused, and one whose time is up so', () => {
    const board = bidDraft();
    const [ace, bee] = board.players;
    render({ ...board, players: [{ ...ace, endsAt: null }, { ...bee, highestBid: 20, teamID: 2, endsAt: new Date(Date.now() - 1000).toISOString() }] }, null);

    expect(text(row('Ace'))).toContain('Paused');
    expect(text(row('Bee'))).toContain('Time is up');
  });

  it('counts down each second', () => {
    jasmine.clock().install();
    jasmine.clock().mockDate(new Date('2026-12-29T20:00:00Z'));
    try {
      const board = bidDraft();
      render({ ...board, players: [{ ...board.players[0], endsAt: '2026-12-29T20:01:05Z' }] }, null);
      expect(text(row('Ace'))).toContain('1:05');
      // A while with no bid, then one: counted from now
      fixture.componentRef.setInput('board', { ...board, players: [bidPlayer(11, 'Ace')] });
      fixture.detectChanges();
      jasmine.clock().tick(20_000);
      fixture.componentRef.setInput('board', { ...board, players: [{ ...board.players[0], endsAt: '2026-12-29T20:05:20Z' }] });
      fixture.detectChanges();
      expect(text(row('Ace'))).toContain('5:00');
      fixture.componentRef.setInput('board', { ...board, players: [{ ...board.players[0], endsAt: '2026-12-29T20:01:25Z' }] });
      fixture.detectChanges();
      jasmine.clock().tick(1000);
      fixture.detectChanges();
      expect(text(row('Ace'))).toContain('1:04');
    } finally {
      // Its timer is the mock clock's: cleared before that goes
      fixture.destroy();
      jasmine.clock().uninstall();
    }
  });

  it('lets staff set the values before the draft starts, the changed ones saved', () => {
    render(bidDraft({ stage: 'Waiting' }), 99, true);
    const save = () => Array.from(el().querySelectorAll('button')).find(b => text(b) === 'Save Values')!;
    expect(save().disabled).toBeTrue();

    type('Value of Cap', '', 'input');
    type('Value of Ace', '80', 'input');
    save().click();
    fixture.detectChanges();

    expect(store.setValues.calls.first().args[0]).toEqual([{ personID: 1, value: null }, { personID: 11, value: 80 }]);
    expect(save().disabled).toBeTrue();
  });

  it('shows no one else the values to set', () => {
    render(bidDraft({ stage: 'Waiting', players: [bidPlayer(12, 'Bee')] }), 2);
    expect(text(el())).toBe('');
  });

  it('shows the open bids of a paused draft, which staff can take away', () => {
    const board = bidDraft();
    const paused: BidDraftDto = { ...board, stage: 'Waiting', players: board.players.map(p => ({ ...p, endsAt: null })) };
    render(paused, 2);
    expect(text(el().querySelector('h2'))).toBe('Open Bids');
    expect(text(row('Ace'))).toBe('Ace 100 Reds Paused');
    expect(row('Bee')).toBeUndefined();
    expect(el().querySelectorAll('button, input')).toHaveSize(0);

    TestBed.resetTestingModule();
    render(paused, 99, true);
    click('Take the bid on Ace away');
    expect(store.removeBid).toHaveBeenCalledOnceWith(11);
  });

  it('says how long a bid stands', () => {
    const board = bidDraft();
    render(board, null);
    const says = (bidSeconds: number) => {
      fixture.componentRef.setInput('board', { ...board, settings: { ...board.settings, bidSeconds } });
      fixture.detectChanges();
      return text(el().querySelector('.hud-muted'));
    };

    expect(says(300)).toContain('stood for 5 minutes; a higher one starts the time over');
    expect(says(60)).toContain('stood for 1 minute;');
    expect(says(90)).toContain('stood for 90 seconds;');
  });

  it('writes the time left in minutes and seconds, and hours when it takes them', () => {
    expect([0, 999, 65_000, 3_725_000, -5].map(timeLeft)).toEqual(['0:00', '0:01', '1:05', '1:02:05', '0:00']);
  });
});
