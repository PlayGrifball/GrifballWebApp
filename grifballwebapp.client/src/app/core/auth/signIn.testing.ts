import { TestBed } from '@angular/core/testing';
import { Router } from '@angular/router';

/** Moves the router (whatever routes the spec gave it) to `url`, as a visitor navigating there would. */
export async function visit(url: string): Promise<void> {
  const router = TestBed.inject(Router);
  router.resetConfig([{ path: '**', children: [] }]);
  await router.navigateByUrl(url);
}
