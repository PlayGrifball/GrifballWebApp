import { PLATFORM_ID } from '@angular/core';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import { provideHttpClient, withXhr } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import type { XboxVerificationDto } from '@api/models';
import { BROWSER_NAVIGATE } from '@shared/linkedAccounts/linkedAccounts.store';
import { XboxVerificationComponent } from './xboxVerification.component';

describe('XboxVerificationComponent', () => {
  let fixture: ComponentFixture<XboxVerificationComponent>;
  let http: HttpTestingController;
  let navigate: jasmine.Spy<(url: string) => void>;

  const el = () => fixture.nativeElement as HTMLElement;
  const url = '/api/me/xbox-verification';

  function create(platform: 'browser' | 'server' = 'browser'): void {
    navigate = jasmine.createSpy('navigate');
    TestBed.configureTestingModule({
      imports: [XboxVerificationComponent],
      providers: [
        provideHttpClient(withXhr()),
        provideHttpClientTesting(),
        { provide: BROWSER_NAVIGATE, useValue: navigate },
        { provide: PLATFORM_ID, useValue: platform },
      ],
    });
    http = TestBed.inject(HttpTestingController);
    fixture = TestBed.createComponent(XboxVerificationComponent);
    fixture.componentRef.setInput('userID', 21);
    fixture.detectChanges();
  }

  function answer(status: XboxVerificationDto): void {
    http.expectOne(url).flush(status);
    fixture.detectChanges();
  }

  afterEach(() => http.verify());

  it('sends a player without a gamertag to Xbox for it', () => {
    create();
    answer({ offered: true, discordOffered: false, gamertag: null });

    el().querySelector('button')!.click();
    http.expectOne('/api/me/external-logins/link-token?provider=Xbox').flush({ token: 'a+b' });

    expect(navigate).toHaveBeenCalledOnceWith('/api/external-logins/link?provider=Xbox&token=a%2Bb');
  });

  it('offers Discord\'s connected Xbox account as the other way, where the server has it', () => {
    create();
    answer({ offered: false, discordOffered: true, gamertag: null });
    const buttons = Array.from(el().querySelectorAll('button')).map(b => b.textContent!.trim());
    expect(buttons).toEqual(['Use the Xbox account connected to my Discord']);

    el().querySelector('button')!.click();
    http.expectOne('/api/me/external-logins/link-token?provider=Discord&purpose=verify').flush({ token: 'a+b' });

    expect(navigate).toHaveBeenCalledOnceWith('/api/external-logins/link?provider=Discord&token=a%2Bb');
  });

  it('offers both ways when the server has both', () => {
    create();
    answer({ offered: true, discordOffered: true, gamertag: null });

    expect(Array.from(el().querySelectorAll('button')).map(b => b.textContent!.trim())).toEqual(['Sign in with Xbox', 'Use the Xbox account connected to my Discord']);
  });

  it('asks a player without a gamertag to add it', () => {
    create();
    answer({ offered: true, discordOffered: false, gamertag: null });

    expect(el().textContent).toContain('Add your gamertag');
  });

  it('asks nothing more once they have a gamertag', () => {
    create();
    answer({ offered: true, discordOffered: true, gamertag: null });
    expect(el().querySelector('button')).not.toBeNull();

    fixture.componentInstance.reload();
    answer({ offered: true, discordOffered: true, gamertag: 'Sgt Grif' });

    expect(el().textContent!.trim()).toBe('');
  });

  it('says why Xbox sign-in could not be started', () => {
    create();
    answer({ offered: true, discordOffered: false, gamertag: null });

    el().querySelector('button')!.click();
    http.expectOne('/api/me/external-logins/link-token?provider=Xbox').flush({ detail: 'Unknown login provider' }, { status: 400, statusText: 'Bad Request' });
    fixture.detectChanges();

    expect(el().querySelector('[role="status"]')!.textContent).toContain('Unknown login provider');
    expect(navigate).not.toHaveBeenCalled();
  });

  it('never tells the player to sign in with Xbox where only Discord is offered', () => {
    create();
    answer({ offered: false, discordOffered: true, gamertag: null });

    expect(el().querySelector('p')!.textContent).not.toContain('Sign in with Xbox');
  });

  it('says the gamertag they have where asked to (the verify page), and nothing on the profile', () => {
    create();
    answer({ offered: true, discordOffered: true, gamertag: 'Sgt Grif' });
    expect(el().textContent!.trim()).toBe('');

    fixture.componentRef.setInput('showsGamertag', true);
    fixture.detectChanges();

    expect(el().textContent).toContain('Your gamertag is Sgt Grif');
    expect(el().querySelector('button')).toBeNull();
  });

  it('asks nothing where the server offers neither way', () => {
    create();
    answer({ offered: false, discordOffered: false, gamertag: null });

    expect(el().textContent!.trim()).toBe('');
  });

  it('shows nothing when the status fails to load', () => {
    create();
    http.expectOne(url).flush('x', { status: 500, statusText: 'Server Error' });
    fixture.detectChanges();

    expect(el().textContent!.trim()).toBe('');
  });

  // The server renders the page as the signed-in user: it draws the prompt too, so it doesn't push the page down when
  // the browser takes over
  it('draws the status on the server too', () => {
    create('server');
    answer({ offered: true, discordOffered: false, gamertag: null });

    expect(el().querySelector('h2')!.textContent).toBe('Add your gamertag');
  });
});
