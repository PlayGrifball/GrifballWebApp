import { provideHttpClient, withXhr } from '@angular/common/http';
import { provideHttpClientTesting } from '@angular/common/http/testing';
import { signal } from '@angular/core';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import { provideRouter } from '@angular/router';
import type { BidDraftDto } from '@api/models';
import { AccountService } from '@core/auth/account.service';
import { By } from '@angular/platform-browser';
import { DraftHelperComponent } from '../draftHelper/draftHelper.component';
import { chooseOption } from '@shared/testing/matSelect';
import { BidDraftComponent, timeLeft } from './bidDraft.component';
import { BidDraftStore } from './bidDraft.store';
import { bidDraft, bidPlayer } from './testBidDraft';

describe('BidDraftComponent', () => {
  let fixture: ComponentFixture<BidDraftComponent>;
  let store: { teams: () => Map<number, unknown>, careers: () => Map<number, unknown>, clockAhead: () => number, bid: jasmine.Spy, pick: jasmine.Spy, removeBid: jasmine.Spy, last: () => null, loadLast: () => void, setMoney: jasmine.Spy, setValues: jasmine.Spy };

  /** The bid draft as `personID` sees it, staff or not. */
  function render(board: BidDraftDto, personID: number | null, staff = false, careers = new Map<number, unknown>()): void {
    store = {
      teams: () => new Map(board.teams.map(t => [t.teamID, t])),
      careers: () => careers,
      clockAhead: () => 0,
      bid: jasmine.createSpy('bid'),
      pick: jasmine.createSpy('pick'),
      removeBid: jasmine.createSpy('removeBid'),
      last: () => null,
      loadLast: () => undefined,
      setMoney: jasmine.createSpy('setMoney'),
      setValues: jasmine.createSpy('setValues'),
    };
    TestBed.configureTestingModule({
      imports: [BidDraftComponent],
      providers: [
        provideRouter([]),
        provideHttpClient(withXhr()),
        provideHttpClientTesting(),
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
  /** The answer yes to the question asked before a bid goes. */
  const confirm = (name: string) => click('Confirm bid on ' + name);
  /** The same, where the bid was made with a number that could not be bid after all (no question asked). */
  const confirmIfAsked = (name: string) => {
    if (el().querySelector(`button[aria-label="Confirm bid on ${name}"]`))
      confirm(name);
  };
  const type = (label: string, value: string, event: string) => {
    const input = el().querySelector<HTMLInputElement>(`input[aria-label="${label}"]`)!;
    input.value = value;
    input.dispatchEvent(new Event(event));
    fixture.detectChanges();
  };

  it('shows a visitor the bids, with nothing to do', () => {
    render(bidDraft(), null);

    expect(text(row('Ace'))).toMatch(/^Ace No stats yet 100 Reds 0:4[23]$/);
    expect(text(row('Bee'))).toBe('Bee No stats yet No bid yet');
    expect(text(row('Cid'))).toBe('Cid Value 595 No stats yet No bid yet');
    expect(el().querySelectorAll('button, input:not([type=search])')).toHaveSize(0);
  });

  it("lets a captain bid with their money, the lowest bid unless they type another", () => {
    render(bidDraft(), 2);

    expect(text(el().querySelector('.money'))).toBe('Blues : 600 left of 600, 3 places to fill, next bid 580 at most');
    click('Bid on Ace');
    confirm('Ace');
    type('Your bid on Bee', '75', 'input');
    click('Bid on Bee');
    confirm('Bee');
    click('Bid on Bee');
    confirm('Bee');

    expect(store.bid.calls.allArgs()).toEqual([[11, 110, 2], [12, 75, 2], [12, 75, 2]]);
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

    // 120 can't win any more: the question says so, and nothing is sent
    expect(text(row('Ace'))).toContain('Ace is at 200 now: the lowest bid is 210.');
    expect(el().querySelector<HTMLButtonElement>('button[aria-label="Confirm bid on Ace"]')!.disabled).toBeTrue();
    expect(store.bid).not.toHaveBeenCalled();
  });

  it('leaves the box as it is typed in, whoever bids meanwhile', () => {
    const board = bidDraft();
    render(board, 2);
    type('Your bid on Ace', '25', 'input');
    outbid(board);
    expect(aceBid().value).toBe('25');

    type('Your bid on Ace', '250', 'input');
    aceBid().dispatchEvent(new KeyboardEvent('keyup', { key: 'Enter' }));
    fixture.detectChanges();
    confirmIfAsked('Ace');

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
    fixture.detectChanges();
    confirmIfAsked('Ace');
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
    confirmIfAsked('Ace');
    fixture.detectChanges();
    expect(aceBid().value).toBe('120');

    // Refused, and the board says why: 160 now. Then someone else bids
    expect(lowest(160)).toBe('160');
    expect(lowest(260)).toBe('160');
    aceBid().dispatchEvent(new KeyboardEvent('keyup', { key: 'Enter' }));
    fixture.detectChanges();
    // 160 can't win any more: the question says so
    expect(text(row('Ace'))).toContain('the lowest bid is 260');
    click('Cancel bid on Ace');
    expect(store.bid.calls.allArgs()).toEqual([[11, 120, 2]]);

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
    confirmIfAsked('Ace');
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
    fixture.detectChanges();
    confirmIfAsked('Ace');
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
    click("Take away the bid on Ace");
    expect(el().querySelector('input[type=number]')).toBeNull();

    chooseOption(fixture, el().querySelector('mat-select')!, 'Blues');
    click('Bid on Bee');
    confirm('Bee');

    expect(store.removeBid).toHaveBeenCalledOnceWith(11);
    expect(store.bid).toHaveBeenCalledOnceWith(12, 10, 2);
  });

  it('asks "Bid 120 on Ace?" first, with what is left afterwards, and sends only on yes', () => {
    render(bidDraft(), 2);
    type('Your bid on Ace', '120', 'input');
    click('Bid on Ace');

    expect(store.bid).not.toHaveBeenCalled();
    expect(text(row('Ace'))).toContain('Bid 120 on Ace? 480 left afterwards.');
    click('Cancel bid on Ace');
    expect(store.bid).not.toHaveBeenCalled();
    expect(aceBid().value).toBe('120');

    click('Bid on Ace');
    confirm('Ace');
    expect(store.bid).toHaveBeenCalledOnceWith(11, 120, 2);
    expect(text(row('Ace'))).not.toContain('left afterwards');
  });

  it('puts a short stat line on each card while bidding: the career, or "No stats yet"', () => {
    const career = { seasons: 2, games: 12, winPercent: 58.33, goalsPerGame: 1.4, killsPerGame: 6.25, titles: 1 };
    render(bidDraft(), null, false, new Map([[11, career], [12, null]]));

    expect(text(row('Ace').querySelector('.stats'))).toBe('2 seasons · 12 games · 58.3% won · 1.4 goals a game · 6.3 kills a game · 1 title');
    expect(text(row('Bee').querySelector('.stats'))).toBe('No stats yet');
    expect(text(row('Cid').querySelector('.stats'))).toBe('No stats yet');
  });

  it('shows a captain who bids the draft helper for their own team, and staff the one for the team chosen', () => {
    const helper = () => fixture.debugElement.query(By.directive(DraftHelperComponent))?.componentInstance as DraftHelperComponent | undefined;
    render(bidDraft(), 2);
    expect(helper()!.teamID()).toBe(2);
    expect(helper()!.draftKey()).not.toContain('100');

    TestBed.resetTestingModule();
    render(bidDraft(), 99, true);
    expect(helper()).toBeUndefined();
    chooseOption(fixture, el().querySelector('mat-select')!, 'Reds');
    expect(helper()!.teamID()).toBe(1);

    TestBed.resetTestingModule();
    render(bidDraft(), null);
    expect(helper()).toBeUndefined();
  });

  it('says in the question when the board changed so that the bid is no longer possible, and sends nothing', () => {
    const board = bidDraft();
    render(board, 2);
    type('Your bid on Ace', '120', 'input');
    click('Bid on Ace');

    fixture.componentRef.setInput('board', { ...board, players: [{ ...board.players[0], highestBid: 150, lowestBid: 160 }] });
    fixture.detectChanges();

    expect(text(row('Ace'))).toContain('Ace is at 150 now: the lowest bid is 160.');
    const yes = el().querySelector<HTMLButtonElement>('button[aria-label="Confirm bid on Ace"]')!;
    expect(yes.disabled).toBeTrue();
    fixture.componentInstance.confirm();
    expect(store.bid).not.toHaveBeenCalled();
  });

  it('says in the question each reason the bid became impossible, and lets the cards move again once the player is sold', () => {
    const board = bidDraft();
    render(board, 2);
    type('Your bid on Ace', '120', 'input');
    click('Bid on Ace');
    const says = (changes: Partial<BidDraftDto>) => {
      fixture.componentRef.setInput('board', { ...board, ...changes });
      fixture.detectChanges();
      return el().querySelector('.question .problem') === null ? '' : text(el().querySelector('.question .problem'));
    };
    const blues = (changes: Partial<BidDraftDto['teams'][number]>) => ({ teams: [board.teams[0], { ...board.teams[1], ...changes }] });

    expect(says({})).toBe('');
    expect(says({ players: [{ ...board.players[0], teamID: 2 }] })).toBe('Blues leads on Ace now.');
    expect(says(blues({ placesLeft: 0 }))).toBe('Blues has no place left.');
    expect(says(blues({ highestNextBid: 90 }))).toBe('Blues can bid 90 at most now.');
    says({ stage: 'Waiting' });
    expect(fixture.componentInstance.question()!.problem).toBe('The bidding is paused.');
    says({ players: board.players.slice(1) });
    expect(el().querySelector('.question')).toBeNull();
    expect(fixture.componentInstance.question()).toBeNull();
  });

  it('goes from a notice to the card of the player, whatever was searched for', () => {
    const board = bidDraft();
    render(board, 1);
    fixture.componentRef.setInput('board', { ...board, players: [{ ...board.players[0], teamID: 2, highestBid: 150, lowestBid: 160 }, ...board.players.slice(1)] });
    fixture.detectChanges();
    const search = el().querySelector<HTMLInputElement>('input[type=search]')!;
    search.value = 'bee';
    search.dispatchEvent(new Event('input'));
    fixture.detectChanges();
    expect(row('Ace')).toBeUndefined();

    click('Go to card of Ace');
    TestBed.tick();

    expect(document.activeElement).toBe(row('Ace').querySelector('a'));
  });

  describe('order and search', () => {
    const soon = (seconds: number) => new Date(Date.now() + seconds * 1000).toISOString();
    const board = () => {
      const base = bidDraft();
      return { ...base, players: [
        bidPlayer(11, 'Ace', { highestBid: 100, lowestBid: 110, teamID: 1, endsAt: soon(42) }),
        bidPlayer(12, 'Bee', { highestBid: 20, lowestBid: 30, teamID: 2, endsAt: soon(10) }),
        bidPlayer(13, 'Cid'), bidPlayer(14, 'Dan'),
        bidPlayer(15, 'Eve', { highestBid: 50, lowestBid: 60, teamID: 1, endsAt: soon(5) }),
      ] };
    };
    const names = () => fixture.componentInstance.players().map(p => p.name);

    it("puts a captain's own highest bids first, then the open bids by time left, then the rest by name", () => {
      render(board(), 2);
      expect(names()).toEqual(['Bee', 'Eve', 'Ace', 'Cid', 'Dan']);
    });

    it('puts a visitor and staff with no team chosen to the open bids first', () => {
      render(board(), null);
      expect(names()).toEqual(['Eve', 'Bee', 'Ace', 'Cid', 'Dan']);
    });

    it('moves no card while a box has the focus, or a finger is down, and sorts again after', () => {
      const first = board();
      render(first, 2);
      const input = el().querySelector<HTMLInputElement>('input[aria-label="Your bid on Cid"]')!;
      input.dispatchEvent(new FocusEvent('focusin', { bubbles: true }));
      // Dan is bid on and is the soonest now
      fixture.componentRef.setInput('board', { ...first, players: first.players.map(p => p.name === 'Dan' ? { ...p, highestBid: 20, lowestBid: 30, teamID: 1, endsAt: soon(1) } : p) });
      fixture.detectChanges();
      expect(names()).toEqual(['Bee', 'Eve', 'Ace', 'Cid', 'Dan']);

      el().querySelector<HTMLInputElement>('input[aria-label="Your bid on Cid"]')!.dispatchEvent(new FocusEvent('focusout', { bubbles: true }));
      fixture.detectChanges();
      expect(names()).toEqual(['Bee', 'Dan', 'Eve', 'Ace', 'Cid']);

      el().querySelector('.players')!.dispatchEvent(new Event('pointerdown', { bubbles: true }));
      fixture.componentRef.setInput('board', { ...first });
      fixture.detectChanges();
      expect(names()).toEqual(['Bee', 'Dan', 'Eve', 'Ace', 'Cid']);
      document.dispatchEvent(new Event('pointerup'));
      fixture.detectChanges();
      expect(names()).toEqual(['Bee', 'Eve', 'Ace', 'Cid', 'Dan']);
    });

    it('sorts again after a number is typed and left, and forgets the number of a player no longer listed', () => {
      const first = board();
      render(first, 2);
      const box = () => el().querySelector<HTMLInputElement>('input[aria-label="Your bid on Cid"]')!;
      box().dispatchEvent(new FocusEvent('focusin', { bubbles: true }));
      type('Your bid on Cid', '120', 'input');
      box().dispatchEvent(new FocusEvent('focusout', { bubbles: true }));
      const danFirst = { ...first, players: first.players.map(p => p.name === 'Dan' ? { ...p, highestBid: 20, lowestBid: 30, teamID: 1, endsAt: soon(1) } : p) };
      fixture.componentRef.setInput('board', danFirst);
      fixture.detectChanges();
      expect(names()).toEqual(['Bee', 'Dan', 'Eve', 'Ace', 'Cid']);
      expect(box().value).toBe('120');

      // Cid is put on a team, and taken off it again
      fixture.componentRef.setInput('board', { ...danFirst, players: danFirst.players.filter(p => p.name !== 'Cid') });
      fixture.detectChanges();
      fixture.componentRef.setInput('board', danFirst);
      fixture.detectChanges();
      expect(box().value).toBe('10');
    });

    it('finds a gamertag', () => {
      render(board(), 2);
      const search = el().querySelector<HTMLInputElement>('input[type=search]')!;
      search.value = 'ev';
      search.dispatchEvent(new Event('input'));
      fixture.detectChanges();
      expect(names()).toEqual(['Eve']);
    });
  });

  it('tells a captain who lost the lead at once, naming the player, the bid and the time, and takes the notice away on dismissing it', () => {
    const board = bidDraft();
    render({ ...board, players: [{ ...board.players[0], teamID: 2, highestBid: 130, lowestBid: 140 }, ...board.players.slice(1)] }, 2);
    expect(el().querySelector('[role=alert]')).toBeNull();

    fixture.componentRef.setInput('board', { ...board, players: [{ ...board.players[0], teamID: 1, highestBid: 150, lowestBid: 160 }, ...board.players.slice(1)] });
    fixture.detectChanges();

    // The news is read out once: the time left, which changes each second, is beside it
    expect(text(el().querySelector('.outbid [role=alert]') ?? document.createElement('i'))).toBe('Outbid on Ace : 150 by Reds');
    expect(text(el().querySelector('.outbid'))).toMatch(/ 0:4[23] left /);
    click('Dismiss the notice about Ace');
    expect(el().querySelector('.outbid')).toBeNull();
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

  it('shows only staff what to set before the draft starts', () => {
    const board = bidDraft({ stage: 'Waiting', players: [bidPlayer(12, 'Bee')] });
    render(board, 2);
    expect(text(el())).toBe('');

    TestBed.resetTestingModule();
    render(board, 99, true);
    expect(Array.from(el().querySelectorAll('h2')).map(text)).toEqual(['Team Money', 'Player Values']);
  });

  describe('the players left, once the bidding is over', () => {
    const left = () => bidDraft({ stage: 'PickingTheRest', biddingEnded: true, onDeckCaptainID: 1, players: [bidPlayer(12, 'Bee'), bidPlayer(13, 'Cid')] });

    it('says how they are picked, and lets only the captain on deck pick, asked first', () => {
      render(left(), 1);
      expect(text(el())).toContain('The captains pick the players left in turn, for no money, until none are left');
      expect(text(row('Bee'))).toBe('Bee No stats yet Pick');

      click('Pick Bee');
      expect(text(row('Bee'))).toContain('Pick Bee for Reds?');
      expect(store.pick).not.toHaveBeenCalled();
      click('Cancel the pick of Bee');
      click('Pick Cid');
      click('Pick: confirm Cid');
      expect(store.pick).toHaveBeenCalledOnceWith(13, 1);
      expect(text(row('Cid'))).not.toContain('Pick Cid for Reds?');
    });

    it('gives another captain and a visitor nothing to pick with, and staff the pick of a captain who does not make it', () => {
      render(left(), 2);
      expect(el().querySelectorAll('.act')).toHaveSize(0);

      TestBed.resetTestingModule();
      render(left(), 99, true);
      click('Pick Bee');
      // The turn passes meanwhile: the question goes
      fixture.componentRef.setInput('board', { ...left(), onDeckCaptainID: 2 });
      fixture.detectChanges();
      expect(text(row('Bee'))).not.toContain('Pick Bee for');
      click('Pick Bee');
      click('Pick: confirm Bee');
      expect(store.pick).toHaveBeenCalledOnceWith(12, 2);
    });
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
    click('Take away the bid on Ace');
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
