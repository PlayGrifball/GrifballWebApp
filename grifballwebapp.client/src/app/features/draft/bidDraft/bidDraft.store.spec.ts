import { provideHttpClient, withXhr } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { MatSnackBar } from '@angular/material/snack-bar';
import type { BidDraftDto, DraftLiveDto, LastBidDraftDto } from '@api/models';
import { LiveService, type LiveMessage } from '@core/live/live.service';
import { LIVE_RELOAD_MS, LIVE_SPREAD_MS } from '@core/live/liveReload';
import { BidDraftStore } from './bidDraft.store';
import { bidDraft } from './testBidDraft';

describe('BidDraftStore', () => {
  const careers = [{ userID: 11, name: 'Ace', region: null, willCaptain: false, timeslots: [], career: { seasons: 2, games: 12, winPercent: 58.3, goalsPerGame: 1.4, killsPerGame: 6.25, titles: 1 } }];
  let store: BidDraftStore;
  let http: HttpTestingController;
  let snackBar: jasmine.SpyObj<MatSnackBar>;
  let watched: { topics: readonly string[], listener: (message: LiveMessage) => void }[];

  beforeEach(() => {
    watched = [];
    snackBar = jasmine.createSpyObj<MatSnackBar>('MatSnackBar', ['open']);
    TestBed.configureTestingModule({
      providers: [
        BidDraftStore,
        provideHttpClient(withXhr()),
        provideHttpClientTesting(),
        { provide: MatSnackBar, useValue: snackBar },
        { provide: LiveService, useValue: { watch: (topics: readonly string[], listener: (message: LiveMessage) => void) => {
          watched.push({ topics, listener });
          return () => undefined;
        } } },
      ],
    });
    store = TestBed.inject(BidDraftStore);
    http = TestBed.inject(HttpTestingController);
  });

  afterEach(() => http.verify());

  /** Season 5's board, loaded. */
  function open(board: BidDraftDto | null = bidDraft()): void {
    store.open(5);
    TestBed.tick();
    http.expectOne('/api/seasons/5/draft/bids').flush(board, board ? {} : { status: 204, statusText: 'No Content' });
    // The players' careers are asked for once the season turns out to have a bid draft
    if (board)
      http.expectOne('/api/seasons/5/draft/pool-details').flush(careers);
  }

  it("loads the season's bid draft, and each team's money", () => {
    open();

    expect(store.board()!.seasonID).toBe(5);
    expect(store.teams().get(1)!.left).toBe(500);
    expect(store.bidding()).toBeTrue();
  });

  it("loads the players' careers once, with the board, and not again for each change pushed", () => {
    open();

    expect(store.careers().get(11)).toEqual(careers[0].career);
    expect(store.careers().get(99)).toBeUndefined();
    watched[0].listener({ topic: 'draft:5', data: { seasonID: 5, teams: [], pool: [], captainsLocked: true, draftOver: false, ending: 'Running', bids: bidDraft({ stage: 'PickingTheRest' }) } satisfies DraftLiveDto });
    http.expectNone('/api/seasons/5/draft/pool-details');
  });

  it('has nothing for a season drafted in turns, nor before a season is known', () => {
    expect(store.board()).toBeNull();
    store.open(0);
    open(null);

    expect(store.board()).toBeNull();
    expect(store.bidding()).toBeFalse();
  });

  it('shows the board pushed with a change, over a load still on its way', () => {
    store.open(5);
    TestBed.tick();
    const loading = http.expectOne('/api/seasons/5/draft/bids');
    expect(watched.map(w => w.topics)).toEqual([['draft:5']]);

    const draft: DraftLiveDto = { seasonID: 5, teams: [], pool: [], captainsLocked: true, draftOver: false, ending: 'Running', bids: bidDraft({ stage: 'PickingTheRest' }) };
    watched[0].listener({ topic: 'draft:5', data: draft });
    watched[0].listener({ topic: 'draft:5', data: { ...draft, seasonID: 6, bids: bidDraft({ stage: 'Over' }) } });
    loading.flush(bidDraft());
    // The careers, once: with the board pushed
    http.expectOne('/api/seasons/5/draft/pool-details').flush(careers);

    expect(store.board()!.stage).toBe('PickingTheRest');
  });

  it('loads the board again once the live connection is back', () => {
    jasmine.clock().install();
    try {
      open();
      watched[0].listener({ topic: null });
      jasmine.clock().tick(LIVE_RELOAD_MS + LIVE_SPREAD_MS);
      http.expectOne('/api/seasons/5/draft/bids').flush(bidDraft({ stage: 'Over' }));
      expect(store.board()!.stage).toBe('Over');
    } finally {
      jasmine.clock().uninstall();
    }
  });

  it("counts by the server's clock", () => {
    open(bidDraft({ now: new Date(Date.now() + 60_000).toISOString() }));

    expect(store.clockAhead()).toBeGreaterThan(55_000);
  });

  it("sends a bid, a pick, a bid taken away, money, values, and the bidding's end", () => {
    open();
    const saved = jasmine.createSpy('saved');

    store.bid(11, 120, 1);
    store.pick(12, 2);
    store.removeBid(11);
    store.setValues([{ personID: 11, value: 50 }], saved);
    store.setMoney([{ teamID: 1, money: 380 }], saved);
    store.endBidding(true);
    store.endBidding(false);

    const sent = (url: string) => {
      const request = http.expectOne(`/api/seasons/5/draft/${url}`);
      expect(request.request.method).toBe('POST');
      request.flush(null, { status: 204, statusText: 'No Content' });
      return request.request.body as unknown;
    };
    expect(sent('bids')).toEqual({ personID: 11, amount: 120, captainID: 1 });
    expect(sent('picks')).toEqual({ seasonID: 5, personID: 12, captainID: 2, onDeckOnly: true });
    expect(sent('bids/remove')).toEqual({ personID: 11 });
    expect(sent('values')).toEqual([{ personID: 11, value: 50 }]);
    expect(sent('money')).toEqual([{ teamID: 1, money: 380 }]);
    expect(saved).toHaveBeenCalledTimes(2);
    sent('bidding/end');
    sent('bidding/reopen');
  });

  it("reads the league's last bid draft for staff, and says why it couldn't", () => {
    open();
    const last: LastBidDraftDto = { seasonID: 3, seasonName: 'Winter', prices: [], money: [] };
    const got = jasmine.createSpy('got');
    expect(store.last()).toBeUndefined();

    store.loadLast(got);
    http.expectOne('/api/seasons/5/draft/last').flush(last);
    expect(got).toHaveBeenCalledOnceWith(last);
    expect(store.last()).toEqual(last);

    // Another season is shown before the answer is in: it isn't that one's
    store.loadLast(got);
    const late = http.expectOne('/api/seasons/5/draft/last');
    store.open(0);
    late.flush(last);
    expect(store.last()).toBeUndefined();
    expect(got).toHaveBeenCalledTimes(1);
    open();

    store.loadLast();
    http.expectOne('/api/seasons/5/draft/last').flush(null, { status: 204, statusText: 'No Content' });
    expect(store.last()).toBeNull();

    store.loadLast(got);
    http.expectOne('/api/seasons/5/draft/last').flush({ detail: "This season isn't drafted by bids" }, { status: 400, statusText: 'Bad Request' });
    expect(snackBar.open).toHaveBeenCalledWith("Last bid draft not loaded: This season isn't drafted by bids", 'Close');
    expect(got).toHaveBeenCalledTimes(1);
  });

  it('says why a bid is refused, and loads the board again', () => {
    open();

    store.bid(11, 5, 1);
    http.expectOne('/api/seasons/5/draft/bids').flush({ title: 'Request refused', detail: 'The lowest bid on this player is 110 now' }, { status: 400, statusText: 'Bad Request' });

    expect(snackBar.open).toHaveBeenCalledWith('Bid not made: The lowest bid on this player is 110 now', 'Close');
    http.expectOne('/api/seasons/5/draft/bids').flush(bidDraft({ stage: 'Over' }));
    expect(store.board()!.stage).toBe('Over');
  });

  it('keeps the board shown when a load fails', () => {
    open();
    store.bid(11, 5, 1);
    http.expectOne('/api/seasons/5/draft/bids').flush(null, { status: 500, statusText: 'Error' });
    http.expectOne('/api/seasons/5/draft/bids').flush(null, { status: 500, statusText: 'Error' });

    expect(store.board()).not.toBeNull();
  });
});
