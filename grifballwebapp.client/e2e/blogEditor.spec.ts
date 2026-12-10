import { expect, test } from '@playwright/test';
import { MOCK_NOW } from './mockApi.mts';
import { mockBackend, open, openList } from './testPages.mts';

// The post editor's toolbar lists, with a real keyboard and mouse: a list takes the focus from the text while it is
// open, and what is picked still applies to the text that was selected.
test('a style, size and font picked from the toolbar apply to the selected text', async ({ page }) => {
  await mockBackend(page, 'admin');
  await open(page, '/blog/new');
  const text = page.getByRole('textbox', { name: 'Post text' });
  await text.click();
  // For 200 ms after it is focused, the editor (ProseMirror) takes a jump to the start of the text for the browser's
  // doing and undoes it. The tests' clock stands still (mockBackend), so Home below would be undone: move it on a second
  await page.clock.setFixedTime(Date.parse(MOCK_NOW) + 1000);
  await page.keyboard.type('Hello world');
  await page.keyboard.press('Home');
  for (let i = 0; i < 'Hello'.length; i++)
    await page.keyboard.press('Shift+ArrowRight');
  const pick = async (list: string, choice: string) => {
    await (await openList(page, list)).getByRole('option', { name: choice, exact: true }).click();
    await expect(text).toBeFocused();
    await expect(page.getByRole('combobox', { name: list, exact: true })).toHaveText(choice);
  };

  await pick('Size', 'Huge');
  await pick('Font', 'Georgia');
  const styled = text.locator('span[style]');
  await expect(styled).toHaveText('Hello');
  await expect(styled).toHaveCSS('font-family', /Georgia/);
  await expect(styled).toHaveAttribute('style', /font-size: 3rem/);

  await pick('Style', 'Heading 2');
  await expect(text.locator('h2')).toHaveText('Hello world');
  // The same text is still selected: typing replaces it
  await page.keyboard.type('Howdy');
  await expect(text).toHaveText('Howdy world');
});
