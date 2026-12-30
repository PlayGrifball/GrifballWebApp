import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import { provideRouter } from '@angular/router';
import type { TeamTradesDto } from '@api/models';
import { LiveMessage, LiveService } from '@core/live/live.service';
import { LIVE_RELOAD_MS, LIVE_SPREAD_MS } from '@core/live/liveReload';
import { noMaterialAnimations } from '@shared/testing/noMaterialAnimations';
import { trade } from '../../../trades/tradeList/trade.stub';
import { TeamTradesComponent } from './teamTrades.component';

describe('TeamTradesComponent', () => {
  let fixture: ComponentFixture<TeamTradesComponent>;
  let http: HttpTestingController;
  let changed: (message: LiveMessage) => void;
  let watched: (readonly string[])[];
  const el = () => fixture.nativeElement as HTMLElement;
  const captains: TeamTradesDto = {
    isCaptain: true, whyClosed: null, trades: [],
    teams: [
      { teamID: 10, teamName: 'Reds', players: [{ userID: 1, name: 'Sarge' }] },
      { teamID: 20, teamName: 'Blues', players: [{ userID: 2, name: 'Church' }, { userID: 3, name: 'Tucker' }] },
      { teamID: 30, teamName: 'Empty', players: [] },
    ],
  };

  beforeEach(() => {
    watched = [];
    const live = {
      watch: (topics: readonly string[], listener: (message: LiveMessage) => void) => {
        watched.push(topics);
        changed = listener;
        return () => undefined;
      },
    };
    TestBed.configureTestingModule({ providers: [{ provide: LiveService, useValue: live }, provideHttpClient(), provideHttpClientTesting(), provideRouter([]), noMaterialAnimations] });
    http = TestBed.inject(HttpTestingController);
    fixture = TestBed.createComponent(TeamTradesComponent);
    // As the route gives them: text
    fixture.componentRef.setInput('teamID', '10');
    fixture.componentRef.setInput('seasonID', '2');
    fixture.detectChanges();
  });

  afterEach(() => http.verify());

  async function answer(team: TeamTradesDto): Promise<void> {
    http.expectOne('/api/teams/10/trades').flush(team);
    await fixture.whenStable();
    fixture.detectChanges();
  }

  const submit = () => el().querySelector<HTMLButtonElement>('button[type=submit]')!;

  it('lets the captain offer one of their players for one of another team', async () => {
    await answer(captains);
    const component = fixture.componentInstance;
    expect(component.mine().map(p => p.name)).toEqual(['Sarge']);
    expect(component.otherTeams().map(t => t.teamName)).toEqual(['Blues']);
    expect(submit().disabled).toBeTrue();
    component.offer(); // nothing picked: nothing sent

    component.player.set(1);
    component.otherPlayer.set(3);
    fixture.detectChanges();
    submit().click();
    const offer = http.expectOne({ method: 'POST', url: '/api/seasons/2/trades' });
    expect(offer.request.body).toEqual({ playerUserID: 1, otherPlayerUserID: 3 });
    offer.flush({ tradeID: 7 });
    fixture.detectChanges();
    await answer({ ...captains, trades: [trade({ canWithdraw: true })] });

    expect(component.player()).toBeNull();
    expect(el().querySelector('[role=status]')!.textContent).toBe('Offered.');
    expect(el().textContent).toContain('Withdraw');
  });

  it('keeps what was picked over a reload, unless that player is gone, and says why an offer was refused', async () => {
    await answer(captains);
    const component = fixture.componentInstance;
    component.player.set(1);
    component.otherPlayer.set(2);
    component.reload();
    fixture.detectChanges();
    await answer({ ...captains, teams: [captains.teams[0], { ...captains.teams[1], players: [{ userID: 3, name: 'Tucker' }] }] });
    expect([component.player(), component.otherPlayer()]).toEqual([1, null]);

    component.otherPlayer.set(3);
    component.offer();
    http.expectOne('/api/seasons/2/trades').flush({ detail: 'Already offered.' }, { status: 409, statusText: 'Conflict' });
    fixture.detectChanges();
    expect(el().querySelector('[role=alert]')!.textContent).toBe('Already offered.');
  });

  it('loads again when a trade or a roster of the season changes', async () => {
    await answer(captains);
    expect(watched).toEqual([['trades:2', 'teams:2']]);
    jasmine.clock().install();
    try {
      changed({ topic: 'trades:2' });
      jasmine.clock().tick(LIVE_RELOAD_MS + LIVE_SPREAD_MS);
    } finally {
      jasmine.clock().uninstall();
    }
    fixture.detectChanges();
    await answer({ ...captains, isCaptain: false, trades: [], teams: [] });
    expect(el().querySelector('section')).toBeNull();
  });

  it("says so when they can't be loaded", async () => {
    http.expectOne('/api/teams/10/trades').flush('x', { status: 500, statusText: 'Server Error' });
    await fixture.whenStable();
    fixture.detectChanges();
    expect(el().querySelector('[role=alert]')!.textContent).toContain("couldn't be loaded");
  });

  it('says why the season takes no trades, in place of the form', async () => {
    await answer({ ...captains, whyClosed: 'The playoffs have started.', teams: [] });
    expect(el().textContent).toContain('The playoffs have started.');
    expect(el().querySelector('form')).toBeNull();
  });

  it('shows anyone else only the trades there are, and nothing when there are none', async () => {
    await answer({ isCaptain: false, whyClosed: null, trades: [], teams: [] });
    expect(el().querySelector('section')).toBeNull();

    fixture.componentInstance.reload();
    fixture.detectChanges();
    await answer({ isCaptain: false, whyClosed: null, trades: [trade({ status: 'Approved' })], teams: [] });
    expect(el().querySelector('form')).toBeNull();
    expect(el().querySelectorAll('.tl-trade')).toHaveSize(1);
  });
});
