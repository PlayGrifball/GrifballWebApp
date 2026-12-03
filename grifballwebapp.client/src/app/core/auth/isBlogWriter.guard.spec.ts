import { signal } from '@angular/core';
import { TestBed } from '@angular/core/testing';
import { ActivatedRouteSnapshot, RouterStateSnapshot } from '@angular/router';
import { Observable, Subject, firstValueFrom } from 'rxjs';
import { MetaInfoResponse } from './accessTokenResponse';
import { AccountService } from './account.service';
import { isBlogWriterGuard } from './isBlogWriter.guard';

describe('isBlogWriterGuard', () => {
  let known: Subject<MetaInfoResponse | null>;
  const writer = signal(false);

  beforeEach(() => {
    known = new Subject();
    writer.set(false);
    TestBed.configureTestingModule({ providers: [{ provide: AccountService, useValue: { whenKnown: () => known, isBlogWriter: writer } }] });
  });

  const run = () => TestBed.runInInjectionContext(() =>
    isBlogWriterGuard({} as ActivatedRouteSnapshot, {} as RouterStateSnapshot)) as Observable<boolean>;

  it('allows a writer once the user is known', async () => {
    const result = firstValueFrom(run());
    writer.set(true);
    known.next({ isWriter: true } as MetaInfoResponse);
    expect(await result).toBe(true);
  });

  it('turns anyone else away, and waits until the user is known', async () => {
    let settled = false;
    const result = firstValueFrom(run()).then(allowed => { settled = true; return allowed; });
    await Promise.resolve();
    expect(settled).toBe(false);

    known.next(null);
    expect(await result).toBe(false);
  });
});
