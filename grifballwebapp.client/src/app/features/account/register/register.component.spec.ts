import { HttpErrorResponse } from '@angular/common/http';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import { RegisterComponent } from './register.component';
import { AccountService } from '@core/auth/account.service';
import { MatSnackBar } from '@angular/material/snack-bar';
import { of, throwError } from 'rxjs';
import { FormsModule } from '@angular/forms';
import { ActivatedRoute, Router } from '@angular/router';
import { provideHttpClient } from '@angular/common/http';
import { provideHttpClientTesting } from '@angular/common/http/testing';
import { noMaterialAnimations } from '@shared/testing/noMaterialAnimations';

describe('RegisterComponent', () => {
  let component: RegisterComponent;
  let fixture: ComponentFixture<RegisterComponent>;
  let mockAccountService: jasmine.SpyObj<AccountService>;
  let mockSnackBar: jasmine.SpyObj<MatSnackBar>;
  let mockActivatedRoute: jasmine.SpyObj<ActivatedRoute>;
  let navigate: jasmine.Spy;

  beforeEach(async () => {
    mockAccountService = jasmine.createSpyObj('AccountService', ['register', 'whenKnown', 'isLoggedIn', 'goToFollowUp']);
    mockAccountService.whenKnown.and.returnValue(of(null));
    mockSnackBar = jasmine.createSpyObj('MatSnackBar', ['open']);
    mockActivatedRoute = jasmine.createSpyObj('ActivatedRoute', [], { snapshot: {} });

    await TestBed.configureTestingModule({
      imports: [RegisterComponent, FormsModule],
      providers: [
        noMaterialAnimations,
        provideHttpClient(),
        provideHttpClientTesting(),
        { provide: AccountService, useValue: mockAccountService },
        { provide: MatSnackBar, useValue: mockSnackBar },
        { provide: ActivatedRoute, useValue: mockActivatedRoute }
      ]
    }).compileComponents();

    navigate = spyOn(TestBed.inject(Router), 'navigate').and.resolveTo(true);
    fixture = TestBed.createComponent(RegisterComponent);
    component = fixture.componentInstance;
    fixture.detectChanges();
  });

  it('should create', () => {
    expect(component).toBeTruthy();
  });

  it('is the providers first: in the panel with the return URL, and no second column', async () => {
    fixture.componentRef.setInput('followUp', '/season/3');
    await fixture.whenStable();

    const panel = fixture.nativeElement.querySelector('.register-panel');
    expect(panel.querySelector('h1')).not.toBeNull();
    expect(panel.querySelector('h2').textContent).toContain('Continue with Discord');
    expect(panel.querySelector('.external-note').textContent).toContain('No need to register first');
    expect(panel.querySelector('.login-discord').getAttribute('href')).toBe('/api/identity/external-login?followUp=%2Fseason%2F3');
    expect(fixture.nativeElement.querySelector('.register-side')).toBeNull();
  });

  it('keeps the registration form shut behind one quiet link, and opens it on a click with a link back to Login', async () => {
    const el: HTMLElement = fixture.nativeElement;
    const link = el.querySelector('.hud-quiet-link') as HTMLButtonElement;
    expect(link.textContent).toContain('Use a username and password instead');
    expect(link.getAttribute('aria-expanded')).toBe('false');
    expect(el.querySelector('form')).toBeNull();
    document.body.appendChild(el);

    link.click();
    await fixture.whenStable();

    expect(link.getAttribute('aria-expanded')).toBe('true');
    expect(el.querySelector('input[name="username"]')).not.toBeNull();
    expect(el.querySelector('.register-password a.hud-quiet-link')!.textContent).toContain('Login');
    expect(document.activeElement).toBe(el.querySelector('input[name="username"]'));
    el.remove();
  });

  it('has the form open from the start for ?method=password', async () => {
    fixture.componentRef.setInput('method', 'password');
    await fixture.whenStable();

    expect(fixture.nativeElement.querySelector('input[name="username"]')).not.toBeNull();
  });

  it('carries the follow-up to Login, and asks for its form so Login does not go on to Discord', () => {
    fixture.componentRef.setInput('followUp', '/season/3?tab=bracket');
    expect(component.loginQuery()).toEqual({ followUp: '/season/3?tab=bracket', method: 'password' });
  });

  for (const followUp of [undefined, '', 'https://evil.example/', '//evil.example']) {
    it(`adds only the password form to Login's link for a follow-up that is not a path on this site (${followUp})`, () => {
      fixture.componentRef.setInput('followUp', followUp);
      expect(component.loginQuery()).toEqual({ method: 'password' });
    });
  }

  it('sends someone already signed in on to the follow-up', () => {
    fixture.componentRef.setInput('followUp', '/dashboard');
    mockAccountService.isLoggedIn.and.returnValue(true);

    component.ngOnInit();

    expect(mockAccountService.goToFollowUp).toHaveBeenCalledOnceWith('/dashboard');
  });

  it('keeps a visitor who is not signed in on the page', () => {
    fixture.componentRef.setInput('followUp', '/dashboard');
    mockAccountService.isLoggedIn.and.returnValue(false);

    component.ngOnInit();

    expect(mockAccountService.goToFollowUp).not.toHaveBeenCalled();
  });

  it('does not look at who is signed in without a follow-up', () => {
    component.ngOnInit();

    expect(mockAccountService.whenKnown).not.toHaveBeenCalled();
  });

  it('has show-password buttons that do not submit the form', async () => {
    fixture.componentRef.setInput('method', 'password');
    await fixture.whenStable();
    const buttons = fixture.nativeElement.querySelectorAll('button[matSuffix]');
    expect(buttons).toHaveSize(2);
    for (const button of buttons)
      expect(button.getAttribute('type')).toBe('button');
  });

  it('should initialize with hidePassword set to true', () => {
    expect(component.hidePassword).toBe(true);
  });

  it('should initialize with hideConfirmPassword set to true', () => {
    expect(component.hideConfirmPassword).toBe(true);
  });

  it('should have password regex pattern defined', () => {
    expect(component.regex).toBeDefined();
    expect(component.regex.length).toBeGreaterThan(0);
  });

  it('should have regex error message defined', () => {
    expect(component.regexErrorMessage).toContain('Minimum 12 characters');
  });

  it('should initialize with empty model', () => {
    expect(component.model).toBeDefined();
  });

  describe('onSubmit', () => {
    // registerForm is a viewChild() signal; swap it for one that returns the stand-in form.
    const stubForm = (form: unknown) => (component as unknown as { registerForm: () => unknown }).registerForm = () => form;

    it('should return early if registerForm is not defined', () => {
      stubForm(undefined);
      
      component.onSubmit();

      expect(mockAccountService.register).not.toHaveBeenCalled();
    });

    it('should return early if form is invalid', () => {
      stubForm({
        valid: false
      });
      
      component.onSubmit();

      expect(mockAccountService.register).not.toHaveBeenCalled();
    });

    it('should call register when form is valid', () => {
      component.model = {
        username: 'testuser',
        password: 'Test@1234567890',
        confirmPassword: 'Test@1234567890',
        gamertag: 'TestGT'
      };
      stubForm({
        valid: true
      });
      mockAccountService.register.and.returnValue(of(undefined));
      
      component.onSubmit();

      expect(mockAccountService.register).toHaveBeenCalledWith(component.model);
    });

    it('should go on to sign in with the new password, keeping the follow-up, only once registered', () => {
      stubForm({ valid: true });
      fixture.componentRef.setInput('followUp', '/season/3');
      mockAccountService.register.and.returnValue(throwError(() => ({ error: 'taken' })));
      component.onSubmit();
      expect(navigate).not.toHaveBeenCalled();

      mockAccountService.register.and.returnValue(of(undefined));
      component.onSubmit();
      expect(navigate).toHaveBeenCalledOnceWith(['/login'], { queryParams: { followUp: '/season/3', method: 'password' } });
    });

    it('should show success message on successful registration', () => {
      stubForm({
        valid: true
      });
      mockAccountService.register.and.returnValue(of(undefined));
      
      component.onSubmit();

      expect(mockSnackBar.open).toHaveBeenCalledWith('Registration Success', 'Close');
    });

    it('should show error message on registration failure', () => {
      stubForm({
        valid: true
      });
      const error = new HttpErrorResponse({ status: 400, error: { title: 'Request refused', status: 400, detail: 'DuplicateUserName: Username already exists' } });
      mockAccountService.register.and.returnValue(throwError(() => error));
      
      component.onSubmit();

      expect(mockSnackBar.open).toHaveBeenCalledWith('Registration failed: DuplicateUserName: Username already exists', 'Close');
    });

    it('should handle registration with full model', () => {
      component.model = {
        username: 'newuser',
        password: 'SecurePass123!@#',
        confirmPassword: 'SecurePass123!@#',
        gamertag: 'NewGamerTag'
      };
      stubForm({
        valid: true
      });
      mockAccountService.register.and.returnValue(of(undefined));
      
      component.onSubmit();

      expect(mockAccountService.register).toHaveBeenCalledWith(jasmine.objectContaining({
        username: 'newuser',
        password: 'SecurePass123!@#',
        gamertag: 'NewGamerTag'
      }));
      expect(mockSnackBar.open).toHaveBeenCalledWith('Registration Success', 'Close');
    });

    it('should use hidePassword property to toggle password visibility', () => {
      expect(component.hidePassword).toBe(true);
      
      component.hidePassword = false;
      expect(component.hidePassword).toBe(false);
      
      component.hidePassword = true;
      expect(component.hidePassword).toBe(true);
    });

    it('should use hideConfirmPassword property to toggle confirm password visibility', () => {
      expect(component.hideConfirmPassword).toBe(true);
      
      component.hideConfirmPassword = false;
      expect(component.hideConfirmPassword).toBe(false);
      
      component.hideConfirmPassword = true;
      expect(component.hideConfirmPassword).toBe(true);
    });
  });
});
