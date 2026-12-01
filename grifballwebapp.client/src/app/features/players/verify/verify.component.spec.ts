import { Component, PLATFORM_ID, input, signal } from '@angular/core';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import { Router, provideRouter } from '@angular/router';
import { of } from 'rxjs';
import { AccountService } from '@core/auth/account.service';
import { XboxVerificationComponent } from '../profile/xboxVerification/xboxVerification.component';
import { VerifyComponent } from './verify.component';

// Its own spec covers the prompt.
@Component({ selector: 'app-xbox-verification', template: '<p>prompt</p>' })
class XboxVerificationStubComponent {
  readonly userID = input.required<number>();
}

describe('VerifyComponent', () => {
  let fixture: ComponentFixture<VerifyComponent>;
  let personID: ReturnType<typeof signal<number | null>>;
  let router: Router;

  function create(platform: 'browser' | 'server' = 'browser'): void {
    TestBed.configureTestingModule({
      imports: [VerifyComponent],
      providers: [
        provideRouter([]),
        { provide: PLATFORM_ID, useValue: platform },
        { provide: AccountService, useValue: { personID, isLoggedIn: () => personID() !== null, whenKnown: () => of(null) } },
      ],
    }).overrideComponent(VerifyComponent, {
      remove: { imports: [XboxVerificationComponent] },
      add: { imports: [XboxVerificationStubComponent] },
    });
    router = TestBed.inject(Router);
    spyOn(router, 'navigate').and.resolveTo(true);
    fixture = TestBed.createComponent(VerifyComponent);
    fixture.detectChanges();
  }

  const el = () => fixture.nativeElement as HTMLElement;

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
});
