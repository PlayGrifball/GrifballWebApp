import { PLATFORM_ID } from '@angular/core';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import { provideHttpClient, withXhr } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { Location } from '@angular/common';
import { ActivatedRoute, convertToParamMap } from '@angular/router';
import { LinkedAccountsComponent, LinkedLogins } from './linkedAccounts.component';
import { HttpErrorResponse } from '@angular/common/http';
import { BROWSER_NAVIGATE, mergeOfferOf } from './linkedAccounts.store';
import { chooseOption, optionLabels, selectedText } from '../testing/matSelect';

describe('LinkedAccountsComponent', () => {
  let fixture: ComponentFixture<LinkedAccountsComponent>;
  let component: LinkedAccountsComponent;
  let http: HttpTestingController;
  let navigate: jasmine.Spy<(url: string) => void>;
  let location: jasmine.SpyObj<Location>;
  let queryParams: Record<string, string>;

  const discord = { loginProvider: 'Discord', providerKey: '111', providerDisplayName: 'Discord', isMain: false, canBeMain: false };
  const providers = [{ name: 'Discord', displayName: 'Discord' }];
  const mine = (over: Partial<LinkedLogins> = {}): LinkedLogins => ({ hasPassword: true, logins: [discord], providers, ...over });

  const el = () => fixture.nativeElement as HTMLElement;
  const buttons = () => Array.from(el().querySelectorAll('button')) as HTMLButtonElement[];
  const button = (label: string) => buttons().find(b => b.textContent!.trim() === label);
  const status = () => el().querySelector('[role="status"]')?.textContent?.trim();

  function create(userID?: number, platform: 'browser' | 'server' = 'browser'): void {
    TestBed.configureTestingModule({
      imports: [LinkedAccountsComponent],
      providers: [
        provideHttpClient(withXhr()),
        provideHttpClientTesting(),
        { provide: ActivatedRoute, useValue: { snapshot: { queryParamMap: convertToParamMap(queryParams) } } },
        { provide: Location, useValue: location },
        { provide: BROWSER_NAVIGATE, useValue: navigate },
        { provide: PLATFORM_ID, useValue: platform },
      ],
    });
    http = TestBed.inject(HttpTestingController);
    fixture = TestBed.createComponent(LinkedAccountsComponent);
    component = fixture.componentInstance;
    if (userID !== undefined)
      fixture.componentRef.setInput('userID', userID);
    fixture.detectChanges();
  }

  function flushMine(body: LinkedLogins): void {
    http.expectOne('/api/me/external-logins').flush(body);
    fixture.detectChanges();
  }

  beforeEach(() => {
    queryParams = {};
    navigate = jasmine.createSpy('navigate');
    location = jasmine.createSpyObj<Location>('Location', ['path', 'replaceState']);
    location.path.and.returnValue('/profile/21?linkCallback=true');
  });

  afterEach(() => http.verify());

  it('says why an Xbox link failed, back on the profile it started from', () => {
    queryParams = { xboxError: 'noProfile' };
    location.path.and.returnValue('/profile/21?xboxError=noProfile');
    create();
    flushMine(mine());

    expect(status()).toContain('no Xbox profile');
    expect(location.replaceState).toHaveBeenCalledWith('/profile/21');
  });

  it('lists your logins with unlink, and a link button per provider', () => {
    create();
    flushMine(mine());

    expect(el().querySelector('.linked-provider')!.textContent).toBe('Discord');
    expect(el().querySelector('.linked-key')!.textContent).toBe('111');
    expect(button('Unlink')).toBeDefined();
    expect(button('Link Discord')).toBeDefined();
    expect(el().querySelector('.linked-hint')).toBeNull();
  });

  it('never offers to unlink your only way to sign in', () => {
    create();
    flushMine(mine({ hasPassword: false }));

    expect(button('Unlink')).toBeUndefined();
    expect(el().querySelector('.linked-hint')!.textContent).toContain('only way to sign in');
  });

  it('lets a sysadmin remove a user\'s only way to sign in', () => {
    create(15);
    http.expectOne('/api/users/15/external-logins').flush(mine({ hasPassword: false }));
    fixture.detectChanges();

    expect(button('Remove')).toBeDefined();
    expect(el().querySelector('.linked-hint')).toBeNull();
  });
  it('offers unlink without a password while another login remains', () => {
    create();
    flushMine(mine({ hasPassword: false, logins: [discord, { ...discord, providerKey: '222' }] }));

    expect(buttons().filter(b => b.textContent!.trim() === 'Unlink')).toHaveSize(2);
  });

  it('says so when nothing is linked', () => {
    create();
    expect(el().querySelector('app-skeleton')!.textContent).toContain('Loading linked accounts…');
    flushMine(mine({ logins: [] }));
    expect(el().textContent).toContain('No linked accounts.');
  });

  it('starts a link and sends the browser to the provider with the token', () => {
    create();
    flushMine(mine());

    button('Link Discord')!.click();
    const req = http.expectOne('/api/me/external-logins/link-token?provider=Discord');
    expect(req.request.method).toBe('POST');
    fixture.detectChanges();
    expect(button('Link Discord')!.disabled).toBeTrue();
    req.flush({ token: 'a+b/c' });

    expect(navigate).toHaveBeenCalledWith('/api/external-logins/link?provider=Discord&token=a%2Bb%2Fc');
  });

  it('reports a link that cannot start', () => {
    create();
    flushMine(mine());

    component.link(providers[0]);
    http.expectOne('/api/me/external-logins/link-token?provider=Discord').flush("Unknown login provider 'Discord'", { status: 400, statusText: 'Bad Request' });
    fixture.detectChanges();

    expect(status()).toBe("Unknown login provider 'Discord'");
    expect(component.busy()).toBeFalse();
    expect(navigate).not.toHaveBeenCalled();
  });

  it('unlinks and reloads', () => {
    create();
    flushMine(mine());

    button('Unlink')!.click();
    const req = http.expectOne('/api/me/external-logins/remove');
    expect(req.request.body).toEqual({ loginProvider: 'Discord', providerKey: '111' });
    req.flush(null);
    flushMine(mine({ logins: [] }));

    expect(status()).toBe('Unlinked Discord');
    expect(el().textContent).toContain('No linked accounts.');
  });

  it("shows the server's reason when unlinking is refused", () => {
    create();
    flushMine(mine());

    component.unlink(discord);
    http.expectOne('/api/me/external-logins/remove').flush('This is your only way to sign in.', { status: 400, statusText: 'Bad Request' });
    fixture.detectChanges();

    expect(status()).toBe('This is your only way to sign in.');
    expect(component.busy()).toBeFalse();
  });

  it('falls back to a generic message without one from the server', () => {
    create();
    http.expectOne('/api/me/external-logins').flush(null, { status: 500, statusText: 'Server Error' });
    fixture.detectChanges();

    expect(status()).toBe('Failed to load linked accounts');
  });

  it('finishes a link on return from the provider and clears the query parameter', () => {
    queryParams = { linkCallback: 'true' };
    create();

    expect(location.replaceState).toHaveBeenCalledWith('/profile/21');
    const req = http.expectOne('/api/me/external-logins');
    expect(req.request.method).toBe('POST');
    req.flush(discord);
    // The list is read again: its skeleton shows under the message meanwhile
    fixture.detectChanges();
    expect(el().querySelector('app-skeleton')).not.toBeNull();
    flushMine(mine());

    expect(status()).toBe('Linked Discord');
  });

  it('leaves a link to the browser while rendering on the server: no call, the URL untouched, its place held by a skeleton', () => {
    queryParams = { linkCallback: 'true' };
    create(undefined, 'server');

    // http.verify (afterEach): neither LinkCallback nor the list is asked for on the server
    expect(location.replaceState).not.toHaveBeenCalled();
    expect(el().querySelector('app-skeleton')!.textContent).toContain('Loading linked accounts…');
  });

  it('still lists your logins while rendering on the server', () => {
    create(undefined, 'server');
    flushMine(mine());
    expect(button('Unlink')).toBeDefined();
  });

  it('explains a login already linked to another account', () => {
    queryParams = { linkCallback: 'true' };
    create();

    http.expectOne('/api/me/external-logins').flush(
      'This Discord account is already linked to another Grifball account. Ask an admin to merge the two accounts.',
      { status: 409, statusText: 'Conflict' });
    flushMine(mine());

    expect(status()).toContain('Ask an admin to merge');
  });

  describe('main accounts', () => {
    const xbox = (key: string, isMain: boolean) => ({ loginProvider: 'Xbox', providerKey: key, providerDisplayName: 'Xbox', isMain, canBeMain: !isMain });

    it('marks the main login, and makes another one the main when asked', () => {
      create();
      flushMine(mine({ logins: [xbox('100', true), xbox('200', false)] }));
      expect(el().querySelectorAll('.linked-main')).toHaveSize(1);

      button('Make main')!.click();
      const req = http.expectOne('/api/me/external-logins/main');
      expect(req.request.body).toEqual({ loginProvider: 'Xbox', providerKey: '200' });
      req.flush(null, { status: 204, statusText: 'No Content' });
      flushMine(mine({ logins: [xbox('100', false), xbox('200', true)] }));

      expect(status()).toBe('Xbox 200 is now the main Xbox account');
    });

    it('says why a main could not be changed', () => {
      create();
      flushMine(mine({ logins: [xbox('100', true), xbox('200', false)] }));

      button('Make main')!.click();
      http.expectOne('/api/me/external-logins/main').flush({ detail: 'No.' }, { status: 400, statusText: 'Bad Request' });
      fixture.detectChanges();

      expect(status()).toBe('No.');
    });

    it('offers no main for a login that cannot be one, and no add form to the player', () => {
      create();
      flushMine(mine({ logins: [{ loginProvider: 'Google', providerKey: 'g', providerDisplayName: 'Google', isMain: false, canBeMain: false }] }));

      expect(button('Make main')).toBeUndefined();
      expect(el().querySelector('.linked-add')).toBeNull();
    });

    it('lets a sysadmin make a login the main for the user, and add one by its ID', () => {
      create(15);
      http.expectOne('/api/users/15/external-logins').flush({ hasPassword: true, logins: [xbox('100', true), xbox('200', false)] });
      fixture.detectChanges();

      button('Make main')!.click();
      http.expectOne('/api/users/15/external-logins/main').flush(null, { status: 204, statusText: 'No Content' });
      http.expectOne('/api/users/15/external-logins').flush({ hasPassword: true, logins: [xbox('100', false), xbox('200', true)] });
      fixture.detectChanges();

      component.addForm.setValue({ provider: 'Discord', key: ' 777 ', main: false });
      component.add();
      const req = http.expectOne({ method: 'POST', url: '/api/users/15/external-logins' });
      expect(req.request.body).toEqual({ loginProvider: 'Discord', providerKey: '777', main: false });
      req.flush(null, { status: 204, statusText: 'No Content' });
      http.expectOne('/api/users/15/external-logins').flush({ hasPassword: true, logins: [] });
      fixture.detectChanges();

      expect(status()).toBe('Added the Discord login');
      expect(component.addForm.controls.key.value).toBe('');
    });

    it('offers a sysadmin the providers, Xbox picked, and adds a login of the one chosen', async () => {
      create(15);
      http.expectOne('/api/users/15/external-logins').flush({ hasPassword: true, logins: [] });
      fixture.detectChanges();
      const provider = el().querySelector('.linked-add mat-select')!;
      // Named by the label that shows, not by an aria-label saying something else
      expect(provider.hasAttribute('aria-label')).toBeFalse();
      expect(provider.closest('mat-form-field')!.querySelector('mat-label')!.textContent!.trim()).toBe('Add a login');
      expect(await selectedText(fixture, provider)).toBe('Xbox (XUID)');
      expect(optionLabels(fixture, provider)).toEqual(['Xbox (XUID)', 'Discord (user ID)']);

      chooseOption(fixture, provider, 'Discord (user ID)');
      component.addForm.patchValue({ key: '777' });
      component.add();

      const req = http.expectOne({ method: 'POST', url: '/api/users/15/external-logins' });
      expect(req.request.body).toEqual({ loginProvider: 'Discord', providerKey: '777', main: true });
      req.flush(null, { status: 204, statusText: 'No Content' });
      http.expectOne('/api/users/15/external-logins').flush({ hasPassword: true, logins: [] });
    });

    it('adds no login for yourself: that is a sysadmin\'s, for someone else', () => {
      create();
      flushMine(mine());

      component.addForm.patchValue({ key: '777' });
      component.add();

      // http.verify (afterEach): nothing was asked for
      expect(status()).toBeUndefined();
    });

    it('says why a login could not be added', () => {
      create(15);
      http.expectOne('/api/users/15/external-logins').flush({ hasPassword: true, logins: [] });

      component.addForm.patchValue({ key: '777' });
      component.add();
      http.expectOne({ method: 'POST', url: '/api/users/15/external-logins' }).flush({ detail: 'No Xbox account has that XUID.' }, { status: 400, statusText: 'Bad Request' });
      fixture.detectChanges();

      expect(status()).toBe('No Xbox account has that XUID.');
      expect(component.addForm.controls.key.value).toBe('777');
    });

    it('adds nothing without an ID', () => {
      create(15);
      http.expectOne('/api/users/15/external-logins').flush({ hasPassword: true, logins: [] });

      component.addForm.patchValue({ key: '   ' });
      component.add();

      // http.verify (afterEach): nothing was asked for
      expect(component.addForm.controls.key.value).toBe('   ');
    });
  });

  describe('a link another account has', () => {
    const refused = { detail: 'This Discord account belongs to another Grifball account, Bob.', mergeToken: 't0k', mergeAccount: 'Bob' };

    function refuse(): void {
      queryParams = { linkCallback: 'true' };
      create();
      http.expectOne('/api/me/external-logins').flush(refused, { status: 409, statusText: 'Conflict' });
      flushMine(mine());
    }

    it('offers to merge it, and merges when asked', () => {
      refuse();
      expect(el().querySelector('.linked-merge')!.textContent).toContain('Bob');

      button('Merge accounts')!.click();
      const req = http.expectOne('/api/me/account-merges');
      expect(req.request.body).toEqual({ token: 't0k' });
      req.flush(null, { status: 204, statusText: 'No Content' });
      flushMine(mine());

      expect(status()).toBe('Merged Bob into this account');
      expect(el().querySelector('.linked-merge')).toBeNull();
    });

    it('says why a merge was refused', () => {
      refuse();

      component.merge();
      http.expectOne('/api/me/account-merges').flush({ detail: 'One of the accounts is locked.' }, { status: 409, statusText: 'Conflict' });
      flushMine(mine());

      expect(status()).toBe('One of the accounts is locked.');
      expect(el().querySelector('.linked-merge')).toBeNull();
    });

    it('leaves both accounts when declined, merging nothing', () => {
      refuse();

      button('Keep them separate')!.click();
      fixture.detectChanges();
      component.merge();

      // http.verify (afterEach): no merge was asked for
      expect(status()).toBe('The accounts were left as they are');
      expect(el().querySelector('.linked-merge')).toBeNull();
    });
  });

  describe('for a sysadmin', () => {
    it("lists the user's logins with remove and no link buttons", () => {
      create(15);
      http.expectOne('/api/users/15/external-logins').flush({ hasPassword: false, logins: [discord, { ...discord, providerKey: '222' }] });
      fixture.detectChanges();

      // And the form to add one by its ID
      expect(buttons().map(b => b.textContent!.trim())).toEqual(['Remove', 'Remove', 'Add']);
      expect(el().querySelector('.linked-providers')).toBeNull();
    });

    it('ignores a link callback parameter', () => {
      queryParams = { linkCallback: 'true' };
      create(15);
      http.expectOne('/api/users/15/external-logins').flush({ hasPassword: true, logins: [] });
      expect(location.replaceState).not.toHaveBeenCalled();
    });

    it("removes one of the user's logins", () => {
      create(15);
      http.expectOne('/api/users/15/external-logins').flush({ hasPassword: true, logins: [discord] });

      component.unlink(discord);
      http.expectOne('/api/users/15/external-logins/remove').flush(null);
      http.expectOne('/api/users/15/external-logins').flush({ hasPassword: true, logins: [] });
      fixture.detectChanges();

      expect(status()).toBe('Unlinked Discord');
    });
  });
});

describe('mergeOfferOf', () => {
  const problem = { detail: 'It is Bob\'s.', mergeToken: 't0k', mergeAccount: 'Bob' };
  const refused = (error: unknown) => new HttpErrorResponse({ status: 409, error });

  it('reads the offer from a problem, or from its JSON text', () => {
    expect(mergeOfferOf(refused(problem))).toEqual({ token: 't0k', account: 'Bob' });
    expect(mergeOfferOf(refused(JSON.stringify(problem)))).toEqual({ token: 't0k', account: 'Bob' });
  });

  it('finds none in any other refusal', () => {
    for (const error of [null, 'not json', '{"detail":"No."}', { detail: 'No.' }, { mergeToken: 5, mergeAccount: 'Bob' }])
      expect(mergeOfferOf(refused(error))).withContext(JSON.stringify(error)).toBeNull();
  });
});

describe('BROWSER_NAVIGATE', () => {
  it('defaults to a full-page navigation', () => {
    expect(typeof TestBed.inject(BROWSER_NAVIGATE)).toBe('function');
  });
});
