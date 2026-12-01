import { Component, PLATFORM_ID, input, signal } from '@angular/core';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import { ActivatedRoute, Router, convertToParamMap, provideRouter } from '@angular/router';
import { Location } from '@angular/common';
import { provideHttpClient, withXhr } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { of } from 'rxjs';
import { AccountService } from '@core/auth/account.service';
import { XboxVerificationComponent } from '../profile/xboxVerification/xboxVerification.component';
import { VerifyComponent } from './verify.component';

// Its own spec covers the prompt.
let reloads = 0;
@Component({ selector: 'app-xbox-verification', template: '<p>prompt</p>' })
class XboxVerificationStubComponent {
  readonly userID = input.required<number>();
  reload(): void {
    reloads++;
  }
}

describe('VerifyComponent', () => {
  let fixture: ComponentFixture<VerifyComponent>;
  let personID: ReturnType<typeof signal<number | null>>;
  let router: Router;
  let http: HttpTestingController;
  let location: jasmine.SpyObj<Location>;
  let query: Record<string, string>;

  function create(platform: 'browser' | 'server' = 'browser'): void {
    TestBed.configureTestingModule({
      imports: [VerifyComponent],
      providers: [
        provideRouter([]),
        provideHttpClient(withXhr()),
        provideHttpClientTesting(),
        { provide: ActivatedRoute, useValue: { snapshot: { queryParamMap: convertToParamMap(query) } } },
        { provide: Location, useValue: location },
        { provide: PLATFORM_ID, useValue: platform },
        { provide: AccountService, useValue: { personID, isLoggedIn: () => personID() !== null, whenKnown: () => of(null) } },
      ],
    }).overrideComponent(VerifyComponent, {
      remove: { imports: [XboxVerificationComponent] },
      add: { imports: [XboxVerificationStubComponent] },
    });
    router = TestBed.inject(Router);
    http = TestBed.inject(HttpTestingController);
    spyOn(router, 'navigate').and.resolveTo(true);
    fixture = TestBed.createComponent(VerifyComponent);
    fixture.detectChanges();
  }

  beforeEach(() => {
    reloads = 0;
    query = {};
    location = jasmine.createSpyObj('Location', ['replaceState']);
  });

  afterEach(() => http.verify());

  const el = () => fixture.nativeElement as HTMLElement;
  const status = () => el().querySelector('[role="status"]')?.textContent?.trim();

  it('shows the signed-in player the prompt, and the way to their profile', () => {
    personID = signal(21);
    create();

    expect(el().querySelector('app-xbox-verification')).not.toBeNull();
    expect(el().querySelector('a')!.getAttribute('href')).toBe('/profile/21');
    expect(router.navigate).not.toHaveBeenCalled();
  });

  it('signs a visitor in first, then comes back', () => {
    personID = signal<number | null>(null);
    create();

    expect(router.navigate).toHaveBeenCalledOnceWith(['/login'], { queryParams: { followUp: '/verify' } });
    expect(el().querySelector('app-xbox-verification')).toBeNull();
  });

  it('leaves the sign-in to the browser while rendering on the server', () => {
    personID = signal<number | null>(null);
    create('server');

    expect(router.navigate).not.toHaveBeenCalled();
  });

  describe('back from Discord', () => {
    const url = '/api/me/xbox-verification/discord';

    beforeEach(() => {
      personID = signal(21);
      query = { discordCallback: 'true' };
    });

    it('finishes the proof, clearing the query parameter', () => {
      create();
      expect(location.replaceState).toHaveBeenCalledWith('/verify');

      http.expectOne(url).flush(null, { status: 204, statusText: 'No Content' });
      fixture.detectChanges();

      expect(status()).toBe('Verified with the Xbox account connected to your Discord.');
      expect(reloads).withContext('the prompt asks again, or it stays on screen over the news').toBe(1);
    });

    it('says why it could not', () => {
      create();

      http.expectOne(url).flush(JSON.stringify({ detail: 'Your Discord has no verified Xbox account connected.' }), { status: 400, statusText: 'Bad Request' });
      fixture.detectChanges();

      expect(status()).toBe('Your Discord has no verified Xbox account connected.');
      expect(el().querySelector('.verify-merge')).toBeNull();
      expect(reloads).toBe(0);
    });

    it('offers to merge the account that has that Discord, and merges when asked', () => {
      create();
      http.expectOne(url).flush(JSON.stringify({ detail: 'It is Bob\'s.', mergeToken: 't0k', mergeAccount: 'Bob' }), { status: 409, statusText: 'Conflict' });
      fixture.detectChanges();
      expect(el().querySelector('.verify-merge')!.textContent).toContain('Bob');

      (Array.from(el().querySelectorAll('button')).find(b => b.textContent!.trim() === 'Merge accounts') as HTMLButtonElement).click();
      const req = http.expectOne('/api/me/account-merges');
      expect(req.request.body).toEqual({ token: 't0k' });
      req.flush(null, { status: 204, statusText: 'No Content' });
      fixture.detectChanges();

      expect(status()).toBe('Merged Bob into this account. Verify with Discord again.');
      expect(el().querySelector('.verify-merge')).toBeNull();
    });

    it('says why a merge was refused', () => {
      create();
      http.expectOne(url).flush(JSON.stringify({ detail: 'x', mergeToken: 't0k', mergeAccount: 'Bob' }), { status: 409, statusText: 'Conflict' });

      fixture.componentInstance.merge();
      http.expectOne('/api/me/account-merges').flush(JSON.stringify({ detail: 'One of the accounts is locked.' }), { status: 409, statusText: 'Conflict' });
      fixture.detectChanges();

      expect(status()).toBe('One of the accounts is locked.');
    });

    it('leaves both accounts when declined, merging nothing', () => {
      create();
      http.expectOne(url).flush(JSON.stringify({ detail: 'x', mergeToken: 't0k', mergeAccount: 'Bob' }), { status: 409, statusText: 'Conflict' });

      fixture.componentInstance.declineMerge();
      fixture.componentInstance.merge();
      fixture.detectChanges();

      // http.verify (afterEach): no merge was asked for
      expect(status()).toBe('The accounts were left as they are.');
    });

    it('does not finish anything for a visitor who is not signed in', () => {
      personID = signal<number | null>(null);
      create();

      expect(http.match(url)).toHaveSize(0);
    });
  });
});
