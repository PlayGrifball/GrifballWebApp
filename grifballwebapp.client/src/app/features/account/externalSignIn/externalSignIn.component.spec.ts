import { ComponentFixture, TestBed } from '@angular/core/testing';
import { PLATFORM_ID } from '@angular/core';
import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { ExternalSignInComponent } from './externalSignIn.component';
import { externalSignInUrl } from './externalSignInUrl';

describe('ExternalSignInComponent', () => {
  let fixture: ComponentFixture<ExternalSignInComponent>;
  let component: ExternalSignInComponent;
  let http: HttpTestingController;

  beforeEach(() => {
    TestBed.configureTestingModule({ providers: [provideHttpClient(), provideHttpClientTesting()] });
    http = TestBed.inject(HttpTestingController);
    fixture = TestBed.createComponent(ExternalSignInComponent);
    component = fixture.componentInstance;
  });

  const providers = (...names: string[]) =>
    http.expectOne('/api/external-logins/providers').flush(names.map(name => ({ name, displayName: name })));

  it('says one button signs in or makes the account, above the buttons, and names only Discord when Xbox is not offered', async () => {
    fixture.detectChanges();
    providers('Discord');
    await fixture.whenStable();

    const el: HTMLElement = fixture.nativeElement;
    expect(el.querySelector('h2')?.textContent).toBe('Continue with Discord');
    expect(el.querySelector('.external-note')?.textContent).toContain('No need to register first');
    expect(el.querySelector('.external-note')?.textContent).toContain('makes your account the first time');
    const discord = el.querySelector('.login-discord') as HTMLElement;
    expect(discord.textContent).toBe('Continue with Discord');
    expect(discord.getAttribute('href')).toBe('/api/identity/external-login');
    expect(el.querySelector('.external-note')?.compareDocumentPosition(discord)).toBe(Node.DOCUMENT_POSITION_FOLLOWING);
  });

  it('keeps the room for Xbox until the server has answered, so nothing moves', async () => {
    fixture.detectChanges();

    const el: HTMLElement = fixture.nativeElement;
    expect(el.querySelector('.external-pending')).not.toBeNull();
    expect(el.querySelector('h2')?.textContent).toBe('Continue with Discord or Xbox');

    providers('Discord');
    await fixture.whenStable();

    expect(el.querySelector('.external-pending')).toBeNull();
  });

  it('names Xbox too, with its own button, when the server offers it', async () => {
    fixture.detectChanges();
    providers('Discord', 'Xbox');
    await fixture.whenStable();

    expect(fixture.nativeElement.querySelector('h2').textContent).toBe('Continue with Discord or Xbox');
    expect(fixture.nativeElement.querySelector('.login-xbox').textContent).toBe('Continue with Xbox');
  });

  for (const [names, offered] of [[['Discord', 'Xbox'], true], [['Discord'], false]] as const) {
    it(`${offered ? 'offers' : 'does not offer'} Xbox sign-in when the server has ${names.join(' and ')}`, async () => {
      fixture.detectChanges();
      providers(...names);
      await fixture.whenStable();

      expect(!!fixture.nativeElement.querySelector('.login-xbox')).toBe(offered);
    });
  }

  it('offers no Xbox sign-in when the providers fail to load', async () => {
    fixture.detectChanges();
    http.expectOne('/api/external-logins/providers').flush('no', { status: 500, statusText: 'Server Error' });
    await fixture.whenStable();

    expect(component.xboxOffered()).toBeFalse();
    expect(fixture.nativeElement.querySelector('.login-xbox')).toBeNull();
  });

  for (const [code, words] of [['noProfile', 'no Xbox profile'], ['child', 'child account'], ['failed', 'Try again'], ['somethingNew', 'Try again']]) {
    it(`says why an Xbox sign-in failed (${code})`, async () => {
      fixture.componentRef.setInput('xboxError', code);
      fixture.detectChanges();
      providers('Discord');
      await fixture.whenStable();

      expect(fixture.nativeElement.querySelector('[role="alert"]').textContent).toContain(words);
    });
  }

  it('says nothing of Xbox when no sign-in failed', async () => {
    fixture.detectChanges();
    providers('Discord');
    await fixture.whenStable();

    expect(fixture.nativeElement.querySelector('[role="alert"]')).toBeNull();
  });

  it('sends the follow-up to both providers', () => {
    fixture.componentRef.setInput('followUp', '/dashboard');
    expect(component.discordUrl()).toBe('/api/identity/external-login?followUp=%2Fdashboard');
    expect(component.xboxUrl()).toBe('/api/identity/external-login?followUp=%2Fdashboard&provider=Xbox');
    fixture.componentRef.setInput('followUp', undefined);
    expect(component.xboxUrl()).toBe('/api/identity/external-login?provider=Xbox');
  });

  it('does not ask the server for providers when drawn on the server', () => {
    TestBed.resetTestingModule();
    TestBed.configureTestingModule({ providers: [provideHttpClient(), provideHttpClientTesting(), { provide: PLATFORM_ID, useValue: 'server' }] });
    const serverFixture = TestBed.createComponent(ExternalSignInComponent);
    serverFixture.detectChanges();

    expect(TestBed.inject(HttpTestingController).match('/api/external-logins/providers')).toEqual([]);
  });
});

describe('externalSignInUrl', () => {
  for (const followUp of ['https://evil.example/', '//evil.example', undefined, null]) {
    it(`leaves out a follow-up that is not a path on this site (${followUp})`, () => {
      expect(externalSignInUrl(followUp)).toBe('/api/identity/external-login');
    });
  }
});
