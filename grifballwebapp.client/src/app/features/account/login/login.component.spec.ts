import { ComponentFixture, TestBed } from '@angular/core/testing';
import { Router, ActivatedRoute } from '@angular/router';
import { LoginComponent } from './login.component';
import { AccountService } from '@core/auth/account.service';
import { PLATFORM_ID } from '@angular/core';
import { of } from 'rxjs';
import { noMaterialAnimations } from '@shared/testing/noMaterialAnimations';
import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';

describe('LoginComponent', () => {
  let component: LoginComponent;
  let fixture: ComponentFixture<LoginComponent>;
  let mockAccountService: jasmine.SpyObj<AccountService>;
  let mockRouter: jasmine.SpyObj<Router>;
  let mockActivatedRoute: jasmine.SpyObj<ActivatedRoute>;

  beforeEach(async () => {
    mockAccountService = jasmine.createSpyObj('AccountService', ['login', 'loginExternal', 'isLoggedIn', 'whenKnown', 'goToFollowUp']);
    mockAccountService.whenKnown.and.returnValue(of(null));
    mockRouter = jasmine.createSpyObj('Router', ['navigate']);
    mockActivatedRoute = jasmine.createSpyObj('ActivatedRoute', [], { snapshot: {} });

    await TestBed.configureTestingModule({
      imports: [LoginComponent],
      providers: [
        noMaterialAnimations,
        provideHttpClient(),
        provideHttpClientTesting(),
        { provide: AccountService, useValue: mockAccountService },
        { provide: Router, useValue: mockRouter },
        { provide: ActivatedRoute, useValue: mockActivatedRoute }
      ]
    }).compileComponents();

    fixture = TestBed.createComponent(LoginComponent);
    component = fixture.componentInstance;
  });

  it('should create', () => {
    expect(component).toBeTruthy();
  });

  it('should initialize with hide set to true', () => {
    expect(component.hide).toBe(true);
  });

  it('should initialize with empty model', () => {
    expect(component.model).toBeDefined();
  });

  it('should have accountService injected', () => {
    expect(component.accountService).toBe(mockAccountService);
  });

  for (const [providers, offered] of [[['Discord', 'Xbox'], true], [['Discord'], false]] as const) {
    it(`${offered ? 'offers' : 'does not offer'} Xbox sign-in when the server has ${providers.join(' and ')}`, async () => {
      fixture.componentRef.setInput('followUp', undefined);
      component.ngOnInit();
      TestBed.inject(HttpTestingController).expectOne('/api/external-logins/providers').flush(providers.map(name => ({ name, displayName: name })));
      await fixture.whenStable();

      expect(!!fixture.nativeElement.querySelector('.login-xbox')).toBe(offered);
    });
  }

  it('offers no Xbox sign-in when the providers fail to load', async () => {
    fixture.componentRef.setInput('followUp', undefined);
    component.ngOnInit();
    TestBed.inject(HttpTestingController).expectOne('/api/external-logins/providers').flush('no', { status: 500, statusText: 'Server Error' });
    await fixture.whenStable();

    expect(component.xboxOffered()).toBeFalse();
    expect(fixture.nativeElement.querySelector('.login-xbox')).toBeNull();
  });

  for (const [code, words] of [['noProfile', 'no Xbox profile'], ['child', 'child account'], ['failed', 'Try again'], ['somethingNew', 'Try again']]) {
    it(`says why an Xbox sign-in failed (${code})`, async () => {
      fixture.componentRef.setInput('xboxError', code);
      await fixture.whenStable();

      expect(fixture.nativeElement.querySelector('[role="alert"]').textContent).toContain(words);
    });
  }

  it('says nothing of Xbox when no sign-in failed', async () => {
    await fixture.whenStable();

    expect(fixture.nativeElement.querySelector('[role="alert"]')).toBeNull();
  });

  it('sends the follow-up to Xbox sign-in too', () => {
    fixture.componentRef.setInput('followUp', '/dashboard');
    expect(component.xboxUrl()).toBe('/api/identity/external-login?followUp=%2Fdashboard&provider=Xbox');
    fixture.componentRef.setInput('followUp', undefined);
    expect(component.xboxUrl()).toBe('/api/identity/external-login?provider=Xbox');
  });

  describe('ngOnInit', () => {
    it('should call loginExternal when callback is true', () => {
      fixture.componentRef.setInput('callback', 'true');
      fixture.componentRef.setInput('followUp', '/dashboard');
      
      component.ngOnInit();

      expect(mockAccountService.loginExternal).toHaveBeenCalledWith('/dashboard');
    });

    it('should call loginExternal without a followUp when none is provided', () => {
      fixture.componentRef.setInput('callback', 'true');
      fixture.componentRef.setInput('followUp', undefined);
      
      component.ngOnInit();

      expect(mockAccountService.loginExternal).toHaveBeenCalledWith(undefined);
    });

    it('should navigate to followUp when already logged in', () => {
      fixture.componentRef.setInput('callback', undefined);
      fixture.componentRef.setInput('followUp', '/dashboard');
      mockAccountService.isLoggedIn.and.returnValue(true);
      
      component.ngOnInit();

      expect(mockAccountService.goToFollowUp).toHaveBeenCalledOnceWith('/dashboard');
    });

    it('sends a visitor to Discord\'s sign-in, with the follow-up', () => {
      fixture.componentRef.setInput('callback', undefined);
      fixture.componentRef.setInput('followUp', '/dashboard');
      mockAccountService.isLoggedIn.and.returnValue(false);
      const leaveFor = spyOn(component as unknown as { leaveFor: (url: string) => void }, 'leaveFor');

      component.ngOnInit();

      expect(leaveFor).toHaveBeenCalledOnceWith('/api/identity/external-login?followUp=%2Fdashboard');
      expect(mockAccountService.goToFollowUp).not.toHaveBeenCalled();
    });

    // The follow-up goes to the API as one query value: its own ?, & and # stay part of it
    for (const [followUp, encoded] of [
      ['/season/3?tab=bracket&x=1', '%2Fseason%2F3%3Ftab%3Dbracket%26x%3D1'],
      ['/profile/5#linked', '%2Fprofile%2F5%23linked'],
      ['/season/3/team/7', '%2Fseason%2F3%2Fteam%2F7'],
    ]) {
      it(`escapes the follow-up ${followUp} for Discord's sign-in, in the link and the redirect`, () => {
        fixture.componentRef.setInput('followUp', followUp);
        mockAccountService.isLoggedIn.and.returnValue(false);
        const leaveFor = spyOn(component as unknown as { leaveFor: (url: string) => void }, 'leaveFor');

        component.ngOnInit();

        const url = '/api/identity/external-login?followUp=' + encoded;
        expect(leaveFor).toHaveBeenCalledOnceWith(url);
        expect(component.discordUrl()).toBe(url);
      });
    }

    for (const followUp of ['https://evil.example/', '//evil.example', '/\\evil.example', 'javascript:alert(1)']) {
      it(`ignores a follow-up off this site (${followUp})`, () => {
        fixture.componentRef.setInput('followUp', followUp);
        mockAccountService.isLoggedIn.and.returnValue(true);
        const leaveFor = spyOn(component as unknown as { leaveFor: (url: string) => void }, 'leaveFor');

        component.ngOnInit();

        expect(leaveFor).not.toHaveBeenCalled();
        expect(mockAccountService.goToFollowUp).not.toHaveBeenCalled();
        expect(component.discordUrl()).toBe('/api/identity/external-login');
      });
    }

    it('waits until the API has said who is signed in before going on', () => {
      fixture.componentRef.setInput('callback', undefined);
      fixture.componentRef.setInput('followUp', '/dashboard');
      mockAccountService.whenKnown.and.returnValue(of());
      mockAccountService.isLoggedIn.and.returnValue(true);

      component.ngOnInit();

      expect(mockAccountService.goToFollowUp).not.toHaveBeenCalled();
    });

    it('should do nothing when callback is not true and no followUp', () => {
      fixture.componentRef.setInput('callback', undefined);
      fixture.componentRef.setInput('followUp', '');
      
      component.ngOnInit();

      expect(mockAccountService.loginExternal).not.toHaveBeenCalled();
      expect(mockAccountService.goToFollowUp).not.toHaveBeenCalled();
    });

    it('should do nothing when callback is false and followUp is undefined', () => {
      fixture.componentRef.setInput('callback', 'false');
      fixture.componentRef.setInput('followUp', undefined);
      
      component.ngOnInit();

      expect(mockAccountService.loginExternal).not.toHaveBeenCalled();
      expect(mockAccountService.goToFollowUp).not.toHaveBeenCalled();
    });
  });

  describe('onSubmit', () => {
    it('should call accountService.login with model', () => {
      component.model = { username: 'testuser', password: 'testpass' };
      
      component.onSubmit();

      expect(mockAccountService.login).toHaveBeenCalledWith({ username: 'testuser', password: 'testpass' }, undefined);
    });

    it('passes the follow-up on, to go to once signed in', () => {
      fixture.componentRef.setInput('followUp', '/season/3?tab=bracket');
      component.model = { username: 'u', password: 'p' };

      component.onSubmit();

      expect(mockAccountService.login).toHaveBeenCalledWith({ username: 'u', password: 'p' }, '/season/3?tab=bracket');
    });

    it('should call accountService.login even with empty model', () => {
      component.model = { username: '', password: '' };
      
      component.onSubmit();

      expect(mockAccountService.login).toHaveBeenCalledWith(jasmine.objectContaining({ username: '', password: '' }), undefined);
    });
  });

  describe('on the server', () => {
    it('only draws the form: no sign-in and no trip to Discord', () => {
      TestBed.resetTestingModule();
      TestBed.configureTestingModule({
        imports: [LoginComponent],
        providers: [
          noMaterialAnimations,
          { provide: AccountService, useValue: mockAccountService },
          { provide: Router, useValue: mockRouter },
          { provide: ActivatedRoute, useValue: mockActivatedRoute },
          { provide: PLATFORM_ID, useValue: 'server' },
        ],
      });
      const serverFixture = TestBed.createComponent(LoginComponent);
      serverFixture.componentRef.setInput('callback', 'true');
      serverFixture.componentRef.setInput('followUp', '/dashboard');

      serverFixture.componentInstance.ngOnInit();

      expect(mockAccountService.loginExternal).not.toHaveBeenCalled();
      expect(mockAccountService.whenKnown).not.toHaveBeenCalled();
    });
  });
});
