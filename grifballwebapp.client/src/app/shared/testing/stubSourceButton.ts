import { Component, input, Type } from '@angular/core';
import { TestBed } from '@angular/core/testing';
import type { SourcePage } from '@api/models';
import { SourceButtonComponent } from '../sourceButton/sourceButton.component';

/** The Source button as a page's spec sees it: the page and key it was given, nothing asked of the server. */
@Component({ selector: 'app-source-button', template: '' })
export class StubSourceButtonComponent {
  readonly page = input.required<SourcePage>();
  readonly key = input.required<string | number | null | undefined>();
  readonly dot = input(false);
}

/** Stubs the Source button of `page` (it asks for its own count, tested with it); call before creating the component. */
export function stubSourceButton(page: Type<unknown>): void {
  TestBed.overrideComponent(page, { remove: { imports: [SourceButtonComponent] }, add: { imports: [StubSourceButtonComponent] } });
}
