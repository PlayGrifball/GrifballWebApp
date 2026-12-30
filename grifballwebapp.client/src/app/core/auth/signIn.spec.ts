import { TestBed } from '@angular/core/testing';
import { Router, provideRouter } from '@angular/router';
import { followUpOf, loginQueryFor, SignInLink } from './signIn';

describe('followUpOf', () => {
  for (const [url, expected] of [
    ['/season/3?tab=bracket#x', '/season/3?tab=bracket#x'],
    ['/blog/2', '/blog/2'],
    ['/', null], ['/?x=1', null], ['/#top', null],
    ['/login', null], ['/login?followUp=%2Fa', null], ['/register', null], ['/register?method=password', null], ['/reset-password?token=t', null],
    ['https://evil.example/', null], ['//evil.example', null], ['', null], [undefined, null], [null, null],
  ] as const)
    it(`${url} comes back to ${expected}`, () => expect(followUpOf(url)).toBe(expected));
});

describe('loginQueryFor', () => {
  it('carries the page, and nothing for home', () => {
    expect(loginQueryFor('/seasons')).toEqual({ followUp: '/seasons' });
    expect(loginQueryFor('/')).toEqual({});
  });
});

describe('SignInLink', () => {
  it('follows the page the visitor is on', async () => {
    TestBed.configureTestingModule({ providers: [provideRouter([{ path: '**', children: [] }])] });
    const router = TestBed.inject(Router);
    const link = TestBed.inject(SignInLink);
    expect(link.queryParams()).toEqual({});

    await router.navigateByUrl('/season/3?tab=bracket');
    expect(link.queryParams()).toEqual({ followUp: '/season/3?tab=bracket' });

    await router.navigateByUrl('/login');
    expect(link.queryParams()).toEqual({});

    await router.navigateByUrl('/');
    expect(link.queryParams()).toEqual({});
  });
});
