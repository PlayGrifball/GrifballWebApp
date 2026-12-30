import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import { provideRouter } from '@angular/router';
import type { TradeDto } from '@api/models';
import { noMaterialAnimations } from '@shared/testing/noMaterialAnimations';
import { trade } from '../tradeList/trade.stub';
import { WaitingTradesComponent } from './waitingTrades.component';

describe('WaitingTradesComponent', () => {
  let fixture: ComponentFixture<WaitingTradesComponent>;
  let http: HttpTestingController;
  const el = () => fixture.nativeElement as HTMLElement;

  beforeEach(() => {
    TestBed.configureTestingModule({ providers: [provideHttpClient(), provideHttpClientTesting(), provideRouter([]), noMaterialAnimations] });
    http = TestBed.inject(HttpTestingController);
    fixture = TestBed.createComponent(WaitingTradesComponent);
    fixture.detectChanges();
  });

  afterEach(() => http.verify());

  async function answer(trades: TradeDto[]): Promise<void> {
    http.expectOne('/api/trades/waiting').flush(trades);
    await fixture.whenStable();
    fixture.detectChanges();
  }

  it('lists the trades to decide, and loads them again after a decision', async () => {
    expect(el().querySelector('app-skeleton')).not.toBeNull();
    await answer([trade({ status: 'Accepted', canDecide: true })]);
    Array.from(el().querySelectorAll('button')).find(b => b.textContent!.includes('Approve'))!.click();
    http.expectOne('/api/trades/7/decision').flush(null);
    fixture.detectChanges();
    await answer([]);

    expect(el().textContent).toContain('No trade is waiting for a decision.');
  });

  it("says so when they can't be loaded", async () => {
    http.expectOne('/api/trades/waiting').flush('x', { status: 500, statusText: 'Server Error' });
    await fixture.whenStable();
    fixture.detectChanges();

    expect(el().querySelector('[role=alert]')!.textContent).toContain("couldn't be loaded");
  });
});
