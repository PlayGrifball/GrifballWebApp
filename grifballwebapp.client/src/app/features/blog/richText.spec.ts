import { isLinkable } from './richText';

describe('isLinkable', () => {
  for (const href of ['https://example.com', 'HTTP://example.com/a', '/seasons', '/season/12?tab=schedule'])
    it(`takes ${href}`, () => expect(isLinkable(href)).toBeTrue());

  for (const href of ['javascript:alert(1)', '//example.com', 'seasons', 'https://', 'https://a b', '/\\example.com', 'https://[', '/a\u0001', `/${'a'.repeat(2000)}`])
    it(`refuses ${JSON.stringify(href)}`, () => expect(isLinkable(href)).toBeFalse());
});
