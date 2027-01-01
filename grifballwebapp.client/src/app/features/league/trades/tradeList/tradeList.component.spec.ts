import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import { provideRouter } from '@angular/router';
import type { TradeDto } from '@api/models';
import { noMaterialAnimations } from '@shared/testing/noMaterialAnimations';
import { trade } from './trade.stub';
import { TradeListComponent } from './tradeList.component';

describe('TradeListComponent', () => {
  let fixture: ComponentFixture<TradeListComponent>;
  let http: HttpTestingController;
  let changed: number;
  const el = () => fixture.nativeElement as HTMLElement;
  const button = (text: string) => Array.from(el().querySelectorAll('button')).find(b => b.textContent!.includes(text));

  function show(trades: TradeDto[], inputs: { isStaff?: boolean, showSeason?: boolean } = {}): void {
    fixture.componentRef.setInput('trades', trades);
    Object.entries(inputs).forEach(([name, value]) => fixture.componentRef.setInput(name, value));
    fixture.detectChanges();
  }

  beforeEach(() => {
    TestBed.configureTestingModule({ providers: [provideHttpClient(), provideHttpClientTesting(), provideRouter([]), noMaterialAnimations] });
    http = TestBed.inject(HttpTestingController);
    fixture = TestBed.createComponent(TradeListComponent);
    changed = 0;
    fixture.componentInstance.changed.subscribe(() => changed++);
  });

  afterEach(() => http.verify());

  it('says who is traded for whom and where it stands, with nothing to press for anyone else', () => {
    show([trade({ status: 'Approved', decidedAt: '2026-10-26T15:30:00Z' })]);

    expect(Array.from(el().querySelectorAll('.tl-side')).map(s => s.textContent!.replace(/\s+/g, ' ').trim())).toEqual(['Sarge from Reds', 'Church from Blues']);
    expect(el().querySelector('.hud-label')!.textContent).toBe('Approved');
    expect(el().querySelectorAll('button')).toHaveSize(0);
  });

  it('lets the captain asked accept or decline', () => {
    show([trade({ canAnswer: true })]);
    button('Accept')!.click();
    const accept = http.expectOne({ method: 'POST', url: '/api/trades/7/answer' });
    expect(accept.request.body).toEqual({ accept: true });
    fixture.detectChanges();
    expect(button('Decline')!.disabled).toBeTrue();
    accept.flush(null);
    expect(changed).toBe(1);
    fixture.detectChanges();

    button('Decline')!.click();
    expect(http.expectOne('/api/trades/7/answer').request.body).toEqual({ accept: false });
  });

  it('lets the captain who offered withdraw, and says why when refused', () => {
    show([trade({ canWithdraw: true })]);
    button('Withdraw')!.click();
    http.expectOne({ method: 'POST', url: '/api/trades/7/withdraw' }).flush({ detail: 'This trade was already decided.' }, { status: 409, statusText: 'Conflict' });
    fixture.detectChanges();

    expect(el().querySelector('[role=alert]')!.textContent).toBe('This trade was already decided.');
    expect(changed).toBe(0);
  });

  it('lets staff approve or reject what both agreed to, with notes', () => {
    show([trade({ status: 'Accepted', canDecide: true })], { isStaff: true, showSeason: true });
    expect(el().textContent).toContain('Winter');
    const notes = el().querySelector('textarea')!;
    notes.value = ' Fine by me ';
    button('Approve')!.click();
    const approve = http.expectOne({ method: 'POST', url: '/api/trades/7/decision' });
    expect(approve.request.body).toEqual({ approve: true, notes: 'Fine by me' });
    approve.flush(null);
    fixture.detectChanges();

    notes.value = '';
    button('Reject')!.click();
    expect(http.expectOne('/api/trades/7/decision').request.body).toEqual({ approve: false, notes: null });
  });

  it("leaves only the ways out of a trade that can't happen any more, and says why", () => {
    show([trade({ status: 'Accepted', canDecide: true, whyNotPossible: 'The playoffs have started.', staffNotes: 'Too late' })], { isStaff: true });

    expect(el().querySelector('.tl-why')!.textContent).toContain('The playoffs have started.');
    expect(el().textContent).toContain('Too late');
    expect(button('Approve')!.disabled).toBeTrue();
    expect(button('Reject')!.disabled).toBeFalse();
  });

  it('says why a trade was closed when a captain changed', () => {
    show([trade({ status: 'CaptainChanged', decidedAt: '2026-10-26T15:30:00Z' })]);
    expect(el().querySelector('.hud-label')!.textContent).toBe('Closed: a team has a new captain');
  });

  it('has nothing for staff to decide before the other captain answers', () => {
    show([trade()], { isStaff: true });
    expect(el().querySelectorAll('button')).toHaveSize(0);
    expect(el().textContent).not.toContain('You are part of this trade');
  });

  it("leaves a staff member's own trade to someone else on staff, and says so", () => {
    show([trade({ status: 'Accepted' })], { isStaff: true });
    expect(el().querySelectorAll('button')).toHaveSize(0);
    expect(el().textContent).toContain('You are part of this trade');
  });
});
