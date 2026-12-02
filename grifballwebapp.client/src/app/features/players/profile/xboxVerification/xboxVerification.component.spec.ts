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

  it('asks an unverified player to prove their gamertag, and leaves for Xbox', () => {
    create();
    answer({ offered: true, discordOffered: false, gamertag: 'Sgt Grif', proof: null });
    expect(el().textContent).toContain('Sgt Grif');

    el().querySelector('button')!.click();
    http.expectOne('/api/me/external-logins/link-token?provider=Xbox').flush({ token: 'a+b' });

    expect(navigate).toHaveBeenCalledOnceWith('/api/external-logins/link?provider=Xbox&token=a%2Bb');
  });

  it('offers Discord\'s connected Xbox account as the other way, where the server has it', () => {
    create();
    answer({ offered: false, discordOffered: true, gamertag: 'Sgt Grif', proof: null });
    const buttons = Array.from(el().querySelectorAll('button')).map(b => b.textContent!.trim());
    expect(buttons).toEqual(['Use the Xbox account connected to my Discord']);

    el().querySelector('button')!.click();
    http.expectOne('/api/me/external-logins/link-token?provider=Discord&purpose=verify').flush({ token: 'a+b' });

    expect(navigate).toHaveBeenCalledOnceWith('/api/external-logins/link?provider=Discord&token=a%2Bb');
  });

  it('offers both ways when the server has both', () => {
    create();
    answer({ offered: true, discordOffered: true, gamertag: null, proof: null });

    expect(Array.from(el().querySelectorAll('button')).map(b => b.textContent!.trim())).toEqual(['Sign in with Xbox', 'Use the Xbox account connected to my Discord']);
  });

  it('asks a player without a gamertag to add it', () => {
    create();
    answer({ offered: true, discordOffered: false, gamertag: null, proof: null });

    expect(el().textContent).toContain('Add your gamertag');
  });

  it('shows a proof made meanwhile once asked again', () => {
    create();
    answer({ offered: true, discordOffered: true, gamertag: 'Sgt Grif', proof: null });
    expect(el().querySelector('button')).not.toBeNull();

    fixture.componentInstance.reload();
    answer({ offered: true, discordOffered: true, gamertag: 'Sgt Grif', proof: 'DiscordConnection' });

    expect(el().querySelector('button')).toBeNull();
    expect(el().textContent).toContain('Verified Xbox account');
  });

  it('says why Xbox sign-in could not be started', () => {
    create();
    answer({ offered: true, discordOffered: false, gamertag: null, proof: null });

    el().querySelector('button')!.click();
    http.expectOne('/api/me/external-logins/link-token?provider=Xbox').flush({ detail: 'Unknown login provider' }, { status: 400, statusText: 'Bad Request' });
    fixture.detectChanges();

    expect(el().querySelector('[role="status"]')!.textContent).toContain('Unknown login provider');
    expect(navigate).not.toHaveBeenCalled();
  });

  it('never tells the player to sign in with Xbox where only Discord is offered', () => {
    create();
    answer({ offered: false, discordOffered: true, gamertag: null, proof: null });

    expect(el().querySelector('p')!.textContent).not.toContain('Sign in with Xbox');
  });

  it('lets a player verified only through Discord sign in with Xbox instead, where it is offered', () => {
    create();
    answer({ offered: true, discordOffered: true, gamertag: 'Alt Account', proof: 'DiscordConnection' });
    expect(el().querySelector('button')!.textContent).toContain('Sign in with Xbox');

    el().querySelector('button')!.click();
    http.expectOne('/api/me/external-logins/link-token?provider=Xbox').flush({ token: 't' });
    expect(navigate).toHaveBeenCalledOnceWith('/api/external-logins/link?provider=Xbox&token=t');
  });

  it('offers a Discord-verified player nothing where Xbox sign-in is not offered', () => {
    create();
    answer({ offered: false, discordOffered: true, gamertag: 'Alt Account', proof: 'DiscordConnection' });

    expect(el().querySelector('button')).toBeNull();
  });

  it('says a verified account is verified, with nothing to press', () => {
    create();
    answer({ offered: true, discordOffered: false, gamertag: 'Sgt Grif', proof: 'XboxSignIn' });

    expect(el().textContent).toContain('Verified Xbox account');
    expect(el().querySelector('button')).toBeNull();
  });

  it('asks nothing where the server cannot verify', () => {
    create();
    answer({ offered: false, discordOffered: false, gamertag: 'Sgt Grif', proof: null });

    expect(el().textContent!.trim()).toBe('');
  });

  it('shows nothing when the status fails to load', () => {
    create();
    http.expectOne(url).flush('x', { status: 500, statusText: 'Server Error' });
    fixture.detectChanges();

    expect(el().textContent!.trim()).toBe('');
  });

  it('leaves the status to the browser while rendering on the server', () => {
    create('server');

    expect(http.match(url)).toHaveSize(0);
  });
});
