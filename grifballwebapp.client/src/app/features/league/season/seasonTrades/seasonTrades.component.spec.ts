import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { signal } from '@angular/core';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import { provideRouter } from '@angular/router';
import { AccountService } from '@core/auth/account.service';
import { noMaterialAnimations } from '@shared/testing/noMaterialAnimations';
import { trade } from '../../trades/tradeList/trade.stub';
import { SeasonTradesComponent } from './seasonTrades.component';

describe('SeasonTradesComponent', () => {
  let fixture: ComponentFixture<SeasonTradesComponent>;
  let http: HttpTestingController;
  const isEventOrganizer = signal(false);
  const el = () => fixture.nativeElement as HTMLElement;

  beforeEach(() => {
    isEventOrganizer.set(false);
    TestBed.configureTestingModule({
      providers: [provideHttpClient(), provideHttpClientTesting(), provideRouter([]), noMaterialAnimations, { provide: AccountService, useValue: { isEventOrganizer } }],
    });
    http = TestBed.inject(HttpTestingController);
    fixture = TestBed.createComponent(SeasonTradesComponent);
    fixture.componentRef.setInput('seasonID', 2);
    fixture.detectChanges();
    http.expectOne('/api/seasons/2/summary').flush({ seasonName: 'Winter', playerStatCount: 0 });
  });

  afterEach(() => http.verify());

  async function settle(): Promise<void> {
    await fixture.whenStable();
    fixture.detectChanges();
  }

  it("shows the season's trades, which staff decide here too", async () => {
    http.expectOne('/api/seasons/2/trades').flush([trade({ status: 'Accepted' })]);
    await settle();
    expect(el().querySelector('.hud-kicker')!.textContent).toContain('Winter');
    expect(el().querySelectorAll('.tl-trade button')).toHaveSize(0);

    isEventOrganizer.set(true);
    fixture.detectChanges();
    expect(el().querySelectorAll('.tl-trade button')).toHaveSize(2);
  });

  it('says when there are none', async () => {
    http.expectOne('/api/seasons/2/trades').flush([]);
    await settle();
    expect(el().textContent).toContain('No trades this season.');
  });

  it("says so when they can't be loaded", async () => {
    http.expectOne('/api/seasons/2/trades').flush('x', { status: 500, statusText: 'Server Error' });
    await settle();
    expect(el().querySelector('[role=alert]')).not.toBeNull();
  });
});
