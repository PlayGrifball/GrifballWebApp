import { ChangeDetectionStrategy, Component, input, signal } from '@angular/core';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import { MatSnackBar } from '@angular/material/snack-bar';
import { provideRouter } from '@angular/router';
import type { BidDraftDto, TeamResponseDto } from '@api/models';
import { SeasonService } from '@api/services/season.service';
import { TeamsService } from '@api/services/teams.service';
import { AccountService } from '@core/auth/account.service';
import { LiveService } from '@core/live/live.service';
import { stubSourceButton } from '@shared/testing/stubSourceButton';
import { of, Subject } from 'rxjs';
import { BidDraftStore } from '../bidDraft/bidDraft.store';
import { bidDraft } from '../bidDraft/testBidDraft';
import { DraftHelperComponent } from '../draftHelper/draftHelper.component';
import { TeamBuilderComponent } from './teamBuilder.component';

/** The draft helper, tested on its own. */
@Component({ selector: 'app-draft-helper', template: '', changeDetection: ChangeDetectionStrategy.OnPush })
class StubDraftHelper {
  readonly seasonID = input<number>();
  readonly draftKey = input<string>();
  readonly teamID = input<number>();
}

/** The draft board of a season drafted by bids; a snake one's is teamBuilder.component.spec.ts. */
describe('TeamBuilderComponent, a bid draft', () => {
  let fixture: ComponentFixture<TeamBuilderComponent>;
  let bids: { board: ReturnType<typeof signal<BidDraftDto | null>>, teams: () => Map<number, unknown>, clockAhead: () => number, open: jasmine.Spy, endBidding: jasmine.Spy };

  const teams: TeamResponseDto[] = [
    { teamID: 1, teamName: 'Reds', captain: { name: 'Cap', personID: 1, order: 1, region: null }, players: [{ name: 'Dee', personID: 14, round: 1, pick: null, region: null, winningBid: 120 }] },
    { teamID: 2, teamName: 'Blues', captain: { name: 'Rival', personID: 2, order: 2, region: null }, players: [] },
  ];

  function render(board: BidDraftDto): void {
    const board$ = signal<BidDraftDto | null>(board);
    const stub = { board: board$, careers: () => new Map(), last: () => null, loadLast: () => undefined, setMoney: () => undefined, setValues: () => undefined, teams: () => new Map(board$()!.teams.map(t => [t.teamID, t])), clockAhead: () => 0, open: jasmine.createSpy('open'), endBidding: jasmine.createSpy('endBidding') };
    bids = stub;
    const api = jasmine.createSpyObj<TeamsService>('TeamsService', ['getTeams', 'getPlayerPool', 'areCaptainsLocked', 'isDraftOver']);
    api.getTeams.and.returnValue(of(teams));
    api.getPlayerPool.and.returnValue(of([{ name: 'Ace', personID: 11, round: null, pick: null, region: null }]));
    api.areCaptainsLocked.and.returnValue(of(true));
    api.isDraftOver.and.returnValue(of(false));
    stubSourceButton(TeamBuilderComponent);
    TestBed.configureTestingModule({
      imports: [TeamBuilderComponent],
      providers: [
        provideRouter([]),
        { provide: BidDraftStore, useValue: bids },
        { provide: TeamsService, useValue: api },
        { provide: SeasonService, useValue: {} },
        { provide: MatSnackBar, useValue: {} },
        { provide: AccountService, useValue: { isEventOrganizer: signal(true), personID: signal(99) } },
        { provide: LiveService, useValue: { presence: signal(null), draftDrags: new Subject(), viewing: () => undefined, watch: () => () => undefined, dragging: () => undefined, dragEnded: () => undefined } },
      ],
    }).overrideComponent(TeamBuilderComponent, { remove: { imports: [DraftHelperComponent] }, add: { imports: [StubDraftHelper] } });
    fixture = TestBed.createComponent(TeamBuilderComponent);
    fixture.componentRef.setInput('seasonID', '5');
    fixture.detectChanges();
  }

  const el = () => fixture.nativeElement as HTMLElement;
  const text = (element: Element | null) => element!.textContent!.replace(/\s+/g, ' ').trim();
  const headings = () => Array.from(el().querySelectorAll('h2')).map(text);
  const button = (label: string) => Array.from(el().querySelectorAll('button')).find(b => text(b) === label);

  it("opens the season's bids, and lists the players up in place of the pool", () => {
    render(bidDraft());

    expect(bids.open).toHaveBeenCalledWith(5);
    expect(headings()).toEqual(['Players Up for Bids', 'Teams']);
    expect(text(el().querySelector('[role="status"]'))).toBe('The players are up for bids');
    expect(fixture.componentInstance.onDeck()).toBeNull();
  });

  it("shows each captain's money, and each player's price", () => {
    render(bidDraft());

    const cards = Array.from(el().querySelectorAll('mat-card.item')).map(text);
    expect(cards.find(c => c.includes('Reds'))).toContain('500 left of 600 2 places');
    expect(cards.find(c => c.includes('Reds'))).toContain('1 Dee · 120');
  });

  it('gives the pool back once the bidding is over, the captain the server says on deck', () => {
    render(bidDraft({ stage: 'PickingTheRest', biddingEnded: true, onDeckCaptainID: 1 }));

    expect(headings()).toEqual(['Players Left', 'Teams', 'Draft Pool']);
    expect(text(el().querySelector('[role="status"]'))).toBe('Cap is on deck');
    button('Reopen Bidding')!.click();
    expect(bids.endBidding).toHaveBeenCalledOnceWith(false);
  });

  it('says a draft under way is paused, not that it has yet to start', () => {
    const status = () => text(el().querySelector('[role="status"]'));
    const board = bidDraft({ stage: 'Waiting' });
    render(board);
    expect(status()).toBe('The draft is paused until the captains are locked');

    // Nothing bid now, but a player bought
    const noBids = board.players.map(p => ({ ...p, highestBid: null, teamID: null, endsAt: null }));
    bids.board.set({ ...board, players: noBids, teams: board.teams.map(t => ({ ...t, bidsOut: 0, spent: 120 })) });
    fixture.detectChanges();
    expect(status()).toBe('The draft is paused until the captains are locked');

    bids.board.set({ ...board, players: noBids, teams: board.teams.map(t => ({ ...t, bidsOut: 0 })) });
    fixture.detectChanges();
    expect(status()).toBe('The draft starts once the captains are locked');
  });

  it('lets staff end the bidding, and says when the draft is over', () => {
    render(bidDraft());
    button('End Bidding')!.click();
    expect(bids.endBidding).toHaveBeenCalledOnceWith(true);

    bids.board.set(bidDraft({ stage: 'Over', biddingEnded: true }));
    fixture.detectChanges();
    expect(text(el().querySelector('[role="status"]'))).toBe('The draft is over');
    expect(button('End Bidding')).toBeUndefined();
    expect(button('Reopen Bidding')).toBeUndefined();
  });
});
